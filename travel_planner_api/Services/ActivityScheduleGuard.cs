using System.Globalization;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

// Checks the proposed interval only. Does not invent durations, move other activities,
// verify opening hours or replace travel estimates with route claims.
internal static class ActivityScheduleGuard
{
    public static bool IsHotelAppointment(string? name) =>
        string.Equals(name?.Trim(), "Nhận phòng", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name?.Trim(), "Trả phòng", StringComparison.OrdinalIgnoreCase);
    public static TimeOnly ParseTime(string? value)
    {
        if (!TimeOnly.TryParseExact(value, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time))
            throw new ArgumentException("Giờ hoạt động phải đúng HH:mm hoặc HH:mm:ss (00:00–23:59:59).");
        return time;
    }

    public static string[] Check(Itinerary trip, ItineraryDay day, IReadOnlyList<ItineraryDestination> activities,
        int? editingId, string name, TimeOnly time, int? duration, string? originalName)
    {
        if (duration is < 1 or > 1440) throw new ArgumentException("Thời lượng phải từ 1 đến 1440 phút.");
        var warnings = new List<string>();
        var input = PlannerPlaceBinding.ReadContext(trip.AiPlanningInputJson)?.Input;
        var firstDay = trip.ItineraryDays.OrderBy(d => d.DayNumber).FirstOrDefault();
        var datedDay = trip.ItineraryDays.OrderBy(d => d.DayNumber).FirstOrDefault(d => d.Date.HasValue);
        var anchor = trip.StartDate ?? (datedDay?.Date is { } date
            ? DateOnly.FromDayNumber(Math.Max(0, date.DayNumber - Math.Max(0, datedDay.DayNumber - 1))) : new DateOnly(2000, 1, 1));
        DateOnly Date(ItineraryDay d) => d.Date ?? anchor.AddDays(Math.Max(0, d.DayNumber - 1));
        long Start(ItineraryDay d, TimeOnly t) => Date(d).DayNumber * 86400L + t.Hour * 3600 + t.Minute * 60 + t.Second;
        string Clock(TimeOnly t) => t.ToString(t.Second == 0 ? "HH:mm" : "HH:mm:ss");
        string Label(ItineraryDay d, TimeOnly t, int? minutes) =>
            $"{(d.Date.HasValue ? d.Date.Value.ToString("dd/MM/yyyy") : $"ngày {d.DayNumber}")} {Clock(t)}" +
            (minutes.HasValue ? $"–{Clock(t.AddMinutes(minutes.Value))}{(t.ToTimeSpan().TotalMinutes + minutes.Value >= 1440 ? " (hôm sau)" : "")}" : " (chưa rõ giờ kết thúc)");
        var start = Start(day, time);
        long? end = duration.HasValue ? start + duration.Value * 60L : null;
        var conflicts = new List<ActivityConflict>();
        var candidate = $"“{name}” ({Label(day, time, duration)})";
        if (!day.Date.HasValue) warnings.Add("Ngày hoạt động chưa xác định; đối chiếu qua ngày đang dựa vào thứ tự ngày trong chuyến.");
        if (!duration.HasValue) warnings.Add("Hoạt động đang sửa/thêm chưa có thời lượng; chưa kiểm tra đầy đủ giờ kết thúc. Hãy bổ sung thời lượng.");

        foreach (var other in activities.Where(a => a.DestinationId != editingId))
        {
            if (other.Day == null || !other.ExpectedArrivalTime.HasValue)
            {
                warnings.Add("Có hoạt động chưa có ngày hoặc giờ bắt đầu; chưa kiểm tra đầy đủ lịch."); continue;
            }
            var otherStart = Start(other.Day, other.ExpectedArrivalTime.Value);
            if (!other.Day.Date.HasValue) warnings.Add("Có hoạt động chưa có ngày; đối chiếu qua ngày đang dựa vào thứ tự ngày trong chuyến.");
            long? otherEnd = other.DurationMinutes.HasValue ? otherStart + other.DurationMinutes.Value * 60L : null;
            if (!other.DurationMinutes.HasValue) warnings.Add("Có hoạt động chưa có thời lượng; chưa kiểm tra đầy đủ các khoảng kết thúc.");
            // Unknown intervals still occupy their start instant, but never get a guessed end.
            var overlaps = start == otherStart ||
                (end.HasValue && otherEnd.HasValue ? start < otherEnd && otherStart < end :
                 end.HasValue ? start <= otherStart && otherStart < end :
                 otherEnd.HasValue && otherStart <= start && start < otherEnd);
            if (overlaps)
                conflicts.Add(new("overlap", other.DestinationId,
                    $"{candidate} trùng “{other.Location?.Name ?? "Hoạt động"}” ({Label(other.Day, other.ExpectedArrivalTime.Value, other.DurationMinutes)})."));
        }

        var travelStartDate = input?.StartDate ?? trip.StartDate ?? firstDay?.Date;
        if (input != null && travelStartDate.HasValue && input.NumberOfDays is >= 1 and <= 30)
        {
            var arrivalDate = travelStartDate.Value;
            var departureDate = arrivalDate.AddDays(input.NumberOfDays - 1);
            if (TimeOnly.TryParseExact(input.ArrivalTime, "HH:mm", out var arrival))
            {
                var boundary = arrivalDate.DayNumber * 86400L + arrival.Hour * 3600 + arrival.Minute * 60;
                if (start < boundary) conflicts.Add(new("before_arrival", null, $"{candidate} nằm trước giờ đến {arrival:HH:mm} ngày {arrivalDate:dd/MM/yyyy}."));
            }
            if (TimeOnly.TryParseExact(input.DepartureTime, "HH:mm", out var departure))
            {
                var boundary = departureDate.DayNumber * 86400L + departure.Hour * 3600 + departure.Minute * 60;
                if (start >= boundary || end > boundary)
                    conflicts.Add(new("after_departure", null, $"{candidate} vượt giờ khởi hành {departure:HH:mm} ngày {departureDate:dd/MM/yyyy}."));
            }
            // Classify from the stored identity, so renaming a logistics row cannot bypass its deadline.
            var roleName = (originalName ?? name).Trim();
            if (string.Equals(roleName, "Nhận phòng", StringComparison.OrdinalIgnoreCase) && TimeOnly.TryParseExact(input.CheckInTime, "HH:mm", out var checkIn))
            {
                var earliest = arrivalDate.DayNumber * 86400L + checkIn.Hour * 3600 + checkIn.Minute * 60;
                if (start < earliest) conflicts.Add(new("checkin_too_early", editingId, $"Chưa được nhận phòng trước {checkIn:HH:mm} ngày {arrivalDate:dd/MM/yyyy} theo thông tin đã lưu."));
            }
            if (string.Equals(roleName, "Trả phòng", StringComparison.OrdinalIgnoreCase) && TimeOnly.TryParseExact(input.CheckOutTime, "HH:mm", out var checkOut))
            {
                var latest = departureDate.DayNumber * 86400L + checkOut.Hour * 3600 + checkOut.Minute * 60;
                if (start >= latest || end > latest) conflicts.Add(new("checkout_too_late", editingId, $"Cần hoàn tất trả phòng trước hoặc đúng {checkOut:HH:mm} ngày {departureDate:dd/MM/yyyy}."));
            }
        }
        if (conflicts.Count > 0) throw new ScheduleConflictException(conflicts);
        return warnings.Distinct().ToArray();
    }
}
