using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

// A read-only data audit. Existing POI coordinates are not promoted into verified gates.
public sealed class KgAccessPilot(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgRouting routing,CatalogAccess access)
{
    public async Task<object> Report(CancellationToken ct)
    {
        access.RequireEditor(); var at=DateTimeOffset.UtcNow;
        var catalog=await legacy.LocationCatalogEntries.AsNoTracking().Where(e=>e.IsActive && e.Status=="approved" &&
            (e.Location.Name.Contains("Datanla") || e.Location.Name.Contains("Tuyền Lâm") || e.Location.Name.Contains("Trúc Lâm")))
            .Select(e=>new { e.Id,e.Location.Name }).Take(20).ToArrayAsync(ct);
        var places=new List<object>(); var roots=new List<(Guid Id,string Name)>();
        foreach(var item in catalog)
        {
            var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==item.Id,ct);
            if(binding==null) { places.Add(new { item.Name,Status="missing_kg_binding" }); continue; }
            roots.Add((binding.EntityId,item.Name));
            var origin=await routing.Candidates(binding.EntityId,"car",at,true,ct);
            var destination=await routing.Candidates(binding.EntityId,"car",at,false,ct);
            places.Add(new { item.Name,EntityId=binding.EntityId,Origin=origin,Destination=destination,EligibleOrigin=origin.Count(p=>p.Status=="valid"),EligibleDestination=destination.Count(p=>p.Status=="valid") });
        }
        // Audit eligibility only; do not send coordinates to any provider as part of this report.
        return new { CheckedAt=at,Places=places,Count=roots.Count,Note="Kiểm kê chỉ đọc; chưa gọi OSRM, chưa xác nhận cổng hoặc sửa tọa độ." };
    }
}
