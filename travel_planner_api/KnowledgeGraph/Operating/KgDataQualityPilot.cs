using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgQualityRow(int CatalogId,string Name,KgOperatingDraft Draft,Guid? VersionId=null,string State="preview",string? RootVisibility=null);
public sealed record KgQualityResult(string PreviewHash,bool Committed,int Places,int Profiles,int OperationallyVerified,KgQualityRow[] Items);
public enum KgReferenceBatch { None, Southern, City }

// Publishes only explicitly sourced observations. No price, access or operating status is auto-approved here.
public sealed class KgDataQualityPilot(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgOperatingReview review,CatalogAccess access)
{
    public static KgOperatingPilotRow[] Load(bool refresh=false,bool identitySample=false,KgReferenceBatch referenceBatch=KgReferenceBatch.None)
    {
        if (new[] { refresh, identitySample, referenceBatch != KgReferenceBatch.None }.Count(selected => selected) > 1)
            throw new ArgumentException("Chọn đúng một tập nguồn.");
        var resource = referenceBatch switch
        {
            KgReferenceBatch.Southern => "southern-references-20261115.json",
            KgReferenceBatch.City => "city-references-20261116.json",
            KgReferenceBatch.None => identitySample ? "identity-sample-20261109.json" : refresh ? "data-quality-20261109.json" : "data-quality.json",
            _ => throw new ArgumentOutOfRangeException(nameof(referenceBatch))
        };
        using var stream=typeof(KgDataQualityPilot).Assembly.GetManifestResourceStream("TravelPlannerAPI.KnowledgeGraph." + resource)!;
        return JsonSerializer.Deserialize<KgOperatingPilotRow[]>(stream,KgOperatingReview.Json)!;
    }
    public async Task<KgQualityResult> Run(bool commit,CancellationToken ct,string? expectedHash=null,bool refresh=false,bool identitySample=false,KgReferenceBatch referenceBatch=KgReferenceBatch.None)
    {
        access.RequireEditor(); var data=Load(refresh,identitySample,referenceBatch); var rows=new List<KgQualityRow>(); var stamps=new List<string>();
        int[]? expectedCatalogIds = referenceBatch switch
        {
            KgReferenceBatch.Southern => [8, 9, 39],
            KgReferenceBatch.City => [4, 18, 19, 37, 38],
            _ => null
        };
        var expectedPlaces = expectedCatalogIds?.Length ?? (identitySample ? 3 : 6);
        var expectedProfiles = referenceBatch == KgReferenceBatch.Southern ? 4 : identitySample || referenceBatch == KgReferenceBatch.City ? 5 : refresh ? 8 : 7;
        var actualIds = data.Select(r => r.CatalogId).ToHashSet();
        if(data.Length!=expectedProfiles || actualIds.Count!=expectedPlaces ||
            expectedCatalogIds != null && !actualIds.SetEquals(expectedCatalogIds))
            throw new InvalidOperationException("Sai tập hồ sơ nguồn đã đối chiếu.");
        foreach(var row in data)
        {
            var draft=row.Draft;
            if(draft.Hours?.Pattern!="unknown" || draft.Hours.Windows.Length!=0 || draft.ValidFrom!=null || draft.ValidTo!=null || draft.Admission!=null ||
                draft.OperationalStatus!=null || (draft.Exceptions?.Length??0)>0 || !(draft.ReferenceFacts?.Length>0) || draft.ServiceScope!="reference_visiting")
                throw new InvalidOperationException("Tập này chỉ công bố nội dung tham khảo, không tự xác nhận lịch, giá hoặc quyền tham quan.");
            var entry=await legacy.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).SingleOrDefaultAsync(e=>e.Id==row.CatalogId,ct);
            var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==row.CatalogId,ct);
            if(entry?.Status!="approved" || !entry.IsActive || binding==null || !PlaceNameSearch.Matches(row.Name,entry.Location.Name,true))
                throw new InvalidOperationException("Danh tính không khớp hồ sơ nguồn; chưa ghi dữ liệu.");
            draft=draft with { EntityId=binding.EntityId }; KgOperatingReview.Validate(draft);
            string? visibility = null;
            if (expectedCatalogIds != null)
            {
                var root = await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == binding.EntityId, ct);
                if (entry.CityKey != "dalat" || entry.Kind != "attraction" ||
                    root is not { TypeCode: "Place", Lifecycle: "active", Visibility: "public" or "control" })
                    throw new InvalidOperationException($"Danh mục #{entry.Id} chưa đủ danh tính để công bố tham khảo.");
                visibility = root.Visibility;
            }
            rows.Add(new(row.CatalogId,row.Name,draft,RootVisibility:visibility)); stamps.Add(entry.Revision+"|"+entry.Status+"|"+entry.IsActive+"|"+binding.EntityId);
        }
        var hash=KgOntology.Hash(JsonSerializer.Serialize(new { Rows=rows,Stamps=stamps },KgOperatingReview.Json));
        if(commit)
        {
            if(hash!=expectedHash) throw new DbUpdateConcurrencyException("Nội dung hoặc danh tính đã đổi; xem trước lại.");
            for(var i=0;i<rows.Count;i++)
            {
                var saved=await review.Submit(rows[i].Draft,ct);
                var pending=saved.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray();
                if(pending.Length>0)
                {
                    if(saved.Blockers.Length>0) throw new InvalidOperationException(string.Join(" ",saved.Blockers));
                    saved=await review.Review(new(saved.VersionId,saved.Revision,"approve",
                        "Đối chiếu và công bố nội dung tham khảo có nguồn; không xác nhận lịch tại ngày đi, giá áp dụng, cổng hoặc quyền tham quan. Giữ nguyên các dữ liệu còn thiếu và mâu thuẫn.",pending),ct);
                }
                rows[i]=rows[i] with { VersionId=saved.VersionId,State=saved.Fields.Any(f=>f.State=="approved")?"reference_published":"historical" };
            }
        }
        return new(hash,commit,expectedPlaces,data.Length,0,rows.ToArray());
    }
}
