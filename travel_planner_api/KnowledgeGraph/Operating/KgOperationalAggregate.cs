using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphDbContext
{
    private void ValidateOperationalAggregate(List<EntityEntry> added)
    {
        var windows = added.Select(e => e.Entity).OfType<KgOpeningWindow>().ToArray();
        var assertions = added.Select(e => e.Entity).OfType<KgAssertion>().ToArray();
        foreach (var link in assertions.Where(a => a.PredicateCode is "ROUTE_FROM" or "ROUTE_TO" or "USING_MODE"))
            if (!added.Select(e => e.Entity).OfType<KgRouteEstimate>().Any(r => r.EntityId == link.SubjectId))
                throw new InvalidOperationException("Đổi điểm đầu/cuối hoặc phương tiện của tuyến phải tạo phiên bản tuyến mới.");
        foreach (var payload in added.Select(e => e.Entity))
        {
            Guid? id = payload switch { KgOpeningSchedule s => s.EntityId, KgScheduleException s => s.EntityId, _ => null };
            if (id != null)
            {
                var slots = windows.Where(w => w.OwnerEntityId == id).ToArray();
                if (slots.Length > 100) throw new ArgumentException("Một phiên bản lịch hỗ trợ tối đa 100 khoảng giờ.");
                if (payload is KgOpeningSchedule schedule) schedule.WindowCount = slots.Length;
                if (payload is KgScheduleException exception) exception.WindowCount = slots.Length;
                var weekly = payload is KgOpeningSchedule { Pattern: "weekly" };
                var custom = payload is KgScheduleException { ExceptionKind: "custom" };
                if ((weekly || custom) != (slots.Length > 0) || slots.Any(w => weekly ? w.Weekday == null : w.Weekday != null))
                    throw new ArgumentException("Lịch tuần/ngoại lệ tùy chỉnh cần khoảng giờ đúng kiểu; lịch đóng/unknown/24h không có khoảng riêng.");
                // Normalize the preceding week's overnight intervals to catch Sunday/Monday overlap too.
                var periods = slots.Select(w => (Start: (w.Weekday ?? 0) * 1440 + w.StartMinute,
                    End: (w.Weekday ?? 0) * 1440 + w.EndMinute)).OrderBy(w => w.Start).ToArray();
                if (periods.Zip(periods.Skip(1)).Any(p => p.First.End > p.Second.Start) ||
                    weekly && periods.Length > 0 && periods[^1].End > periods[0].Start + 7 * 1440)
                    throw new ArgumentException("Các khoảng mở cửa trong một phiên bản lịch bị chồng lấn.");
            }
            if (payload is KgOpeningWindow window && !added.Any(e => e.Entity is KgOpeningSchedule s && s.EntityId == window.OwnerEntityId ||
                    e.Entity is KgScheduleException x && x.EntityId == window.OwnerEntityId))
                throw new ArgumentException("Khoảng giờ phải thuộc payload lịch hoặc ngoại lệ đúng kiểu.");
            if (payload is KgRouteEstimate route)
            {
                foreach (var predicate in new[] { "ROUTE_FROM", "ROUTE_TO", "USING_MODE" })
                    if (assertions.Count(a => a.SubjectId == route.EntityId && a.PredicateCode == predicate && a.RecordedTo == null) != 1)
                        throw new ArgumentException("Phiên bản tuyến mới cần đúng một điểm đầu, điểm cuối và phương tiện cùng lần ghi.");
                var modeId = assertions.Single(a => a.SubjectId == route.EntityId && a.PredicateCode == "USING_MODE").ObjectId!.Value;
                var mode = added.Select(e => e.Entity).OfType<KgTravelMode>().SingleOrDefault(m => m.EntityId == modeId) ?? TravelModes.Find(modeId);
                if (mode == null || mode.ProfileVersion != route.ProfileVersion)
                    throw new ArgumentException("Profile tuyến không khớp phương tiện.");
                foreach (var positionId in new[] { route.FromPositionId, route.ToPositionId })
                    if (!added.Select(e => e.Entity).OfType<KgPosition>().Any(p => p.EntityId == positionId) && Positions.Find(positionId) == null)
                        throw new ArgumentException("Tuyến cần phiên bản tọa độ có kiểu.");
                foreach (var (predicate, positionId) in new[] { ("ROUTE_FROM", route.FromPositionId), ("ROUTE_TO", route.ToPositionId) })
                {
                    var accessId = assertions.Single(a => a.SubjectId == route.EntityId && a.PredicateCode == predicate).ObjectId!.Value;
                    if (!assertions.Any(a => a.SubjectId == accessId && a.PredicateCode == "HAS_POSITION" && a.ObjectId == positionId && a.RecordedTo == null) &&
                        !Assertions.Any(a => a.SubjectId == accessId && a.PredicateCode == "HAS_POSITION" && a.ObjectId == positionId && a.RecordedTo == null))
                        throw new ArgumentException("Tọa độ phiên bản tuyến không thuộc điểm tiếp cận tương ứng.");
                }
            }
        }
    }
}
