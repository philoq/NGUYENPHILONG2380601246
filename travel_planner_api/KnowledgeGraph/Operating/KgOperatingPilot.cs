using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgOperatingPilotRow(int CatalogId,string Name,KgOperatingDraft Draft);
public static class KgOperatingPilot
{
    public static async Task<object> Import(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgOperatingReview review,CatalogAccess access,CancellationToken ct)
    {
        access.RequireEditor();
        using var stream=typeof(KgOperatingPilot).Assembly.GetManifestResourceStream("TravelPlannerAPI.KnowledgeGraph.operating-pilot.json")!;
        var rows=(await JsonSerializer.DeserializeAsync<KgOperatingPilotRow[]>(stream,KgOperatingReview.Json,ct))!;
        var drafts=new List<KgOperatingDraft>();
        foreach(var row in rows)
        {
            var entry=await legacy.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).SingleOrDefaultAsync(e=>e.Id==row.CatalogId,ct);
            var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==row.CatalogId,ct);
            if(entry?.Status!="approved" || !entry.IsActive || binding==null || !PlaceNameSearch.Matches(row.Name,entry.Location.Name,true))
                throw new InvalidOperationException($"Hồ sơ #{row.CatalogId} không khớp danh tính đã đối chiếu; dừng nhập dữ liệu thử nghiệm.");
            var draft=row.Draft with { EntityId=binding.EntityId }; KgOperatingReview.Validate(draft); drafts.Add(draft);
        }
        var results=new List<object>();
        // Each record is atomic and content-addressed. Re-running after a failure resumes without duplicating records.
        foreach(var draft in drafts)
        { var result=await review.Submit(draft,ct); results.Add(new { draft.EntityId,result.VersionId,Pending=result.Fields.Count(f=>f.State=="pending") }); }
        return new { Records=results,Message="Nguồn tham khảo đã nhập; lịch tuần, hiệu lực và quyền tham quan chưa được tự xác nhận." };
    }
}
