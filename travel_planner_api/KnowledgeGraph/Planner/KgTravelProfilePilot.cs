using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;
public sealed record TravelProfileTarget(int CatalogId,string Name,Guid EntityId,string Revision,string ProfileHash);
public sealed record TravelProfilePreview(string Token,TravelProfileTarget[] Targets);
public sealed class KgTravelProfilePilot(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,KgOperatingReview review)
{
    private static TravelExperienceProfile[] SelectProfiles(IReadOnlyCollection<int>? catalogIds)
    {
        var profiles = KgTravelProfiles.Load();
        if (catalogIds == null) return profiles;
        var selected = profiles.Where(p => catalogIds.Contains(p.CatalogId)).ToArray();
        if (selected.Length == 0 || selected.Length != catalogIds.Count)
            throw new ArgumentException("Chọn các mã hồ sơ trải nghiệm hợp lệ và không trùng.");
        return selected;
    }

    public async Task<TravelProfilePreview> Preview(CancellationToken ct=default, IReadOnlyCollection<int>? catalogIds=null)
    {
        access.RequireEditor();var rows=SelectProfiles(catalogIds);var targets=new List<TravelProfileTarget>();
        var policies=await (from p in kg.Policies.AsNoTracking() join s in kg.Sources.AsNoTracking() on p.SourceId equals s.Id
            where s.SourceKey=="internal:operating-review" orderby p.RecordedAt descending select p).Take(2).ToArrayAsync(ct);
        if(policies.Length==0 || policies.Length>1 && policies[0].RecordedAt==policies[1].RecordedAt || policies[0].Version!="operating-review-v1" ||
            policies[0].Status!="approved" || !policies[0].AllowStoreMetadata || !policies[0].AllowStoreContent || !policies[0].AllowDisplay || policies[0].ExpiresAt<=DateTime.UtcNow)
            throw new InvalidOperationException("Chính sách nguồn đánh giá nội bộ chưa đủ điều kiện; không mở thêm quyền nguồn.");
        foreach(var p in rows)
        {
            var entry=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).SingleAsync(c=>c.Id==p.CatalogId,ct);
            var roots=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==entry.Id select e).ToArrayAsync(ct);
            if(entry.Status!="approved" || !entry.IsActive || entry.CityKey!="dalat" || entry.Kind!="attraction" || !DalatPlanningIdentity.SameName(p.Name,entry.Location.Name) ||
                roots.Length!=1 || roots[0].TypeCode!="Place" || roots[0].Visibility!="public" || roots[0].Lifecycle!="active")throw new InvalidOperationException("Chưa đủ danh tính công khai cho hồ sơ "+p.CatalogId);
            targets.Add(new(entry.Id,entry.Location.Name,roots[0].Id,entry.Revision,KgTravelProfiles.ProfileHash(p)));
        }
        var risks=await new KgPublicReferences(kg).IdentityRisks(rows.Select(p=>p.CatalogId).ToArray(),ct);
        risks.UnionWith(await new KgPublicReferences(kg).OperationRisks(rows.Select(p=>p.CatalogId).ToArray(),ct));
        if(risks.Count>0)throw new InvalidOperationException("Có cảnh báo danh tính/hoạt động cần giữ lại: "+string.Join(",",risks));
        return new(KgOntology.Hash(JsonSerializer.Serialize(new{KgTravelProfiles.Version,Targets=targets,Policy=policies[0]})),targets.ToArray());
    }
    // Per-profile review checkpoints are durable and idempotent; this is not an all-or-nothing multi-source transaction.
    public async Task<Guid[]> Publish(string token,CancellationToken ct=default, IReadOnlyCollection<int>? catalogIds=null)
    {
        access.RequireEditor();var initial=await Preview(ct,catalogIds);if(initial.Token!=token)throw new DbUpdateConcurrencyException("Hồ sơ hoặc danh tính đã đổi; xem lại trước khi duyệt.");
        var versions=new List<Guid>();
        foreach(var profile in SelectProfiles(catalogIds))
        {
            if((await Preview(ct,catalogIds)).Token!=token)throw new DbUpdateConcurrencyException("Điều kiện lô đã đổi; giữ các checkpoint đã hoàn tất.");
            var target=initial.Targets.Single(t=>t.CatalogId==profile.CatalogId);
            var draft=new KgOperatingDraft(target.EntityId,profile.SourceUrl,profile.Locator,profile.CheckedAt,
                "Đối chiếu ngắn đặc điểm địa điểm từ nguồn công khai. Gợi ý hoạt động, nhãn và khoảng thời lượng do ứng dụng đặt, được duyệt riêng theo digest; không lưu bài viết gốc, không xác nhận giờ/giá/quyền ngày đi.",
                ServiceScope:KgTravelProfiles.Scope,Hours:new("unknown","Asia/Ho_Chi_Minh",[]),
                ReferenceFacts:[new("scope",profile.SourceFact)],AppProfileHash:target.ProfileHash);
            var saved=await review.Submit(draft,ct);var pending=saved.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray();
            if(saved.Blockers.Length>0)throw new InvalidOperationException(string.Join(" ",saved.Blockers));
            if(pending.Length>0)await review.Review(new(saved.VersionId,saved.Revision,"approve","Duyệt đặc điểm tham khảo và digest hồ sơ ứng dụng; thời lượng/nhãn là giả định, không nâng giờ, giá hoặc quyền tham quan.",pending),ct);
            versions.Add(saved.VersionId);
        }
        return versions.ToArray();
    }
}
