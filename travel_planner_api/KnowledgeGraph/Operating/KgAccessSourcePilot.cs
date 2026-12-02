using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgAccessSourceProof(long NodeId,int NodeVersion,DateTimeOffset NodeChangedAt,long ParkingWayId,int ParkingWayVersion,
    long RoadWayId,int RoadWayVersion,string Highway,bool SharedNode,string ContextUrl,DateTimeOffset DatasetTimestamp,bool BindingVerified);
public sealed record KgAccessSourceItem(int CatalogId,string Name,KgAccessSourceProof Proof,KgAccessDraft Draft);
public sealed record KgAccessSourceManifest(string Schema,DateTimeOffset SourceCheckedAt,string Attribution,KgAccessSourceItem[] Items,JsonElement HeldFeatures);
public sealed record KgAccessSourceRow(int CatalogId,string Name,KgAccessSourceProof Proof,KgAccessDraft Draft,string[] DataGaps,Guid? VersionId=null,string? State=null);
public sealed record KgAccessSourceResult(bool Committed,string PreviewHash,KgAccessSourceRow[] Items,int ReadyForRouting,JsonElement HeldFeatures);
public sealed record KgAccessSourceProbe(string From,string To,string Status,bool CanUseForPlanning,KgRouteObservation? Observation,string[] Limitations);

// Fixed, source-researched pilot only. Importing an observation never approves access or invents validity.
public sealed class KgAccessSourcePilot(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgAccessReview review,CatalogAccess access,IKgRouteProvider provider)
{
    public static KgAccessSourceManifest Load()
    {
        using var stream=typeof(KgAccessSourcePilot).Assembly.GetManifestResourceStream("TravelPlannerAPI.KnowledgeGraph.access-source-pilot.json")!;
        return JsonSerializer.Deserialize<KgAccessSourceManifest>(stream,KgAccessReview.Json)!;
    }
    public static void Validate(KgAccessSourceManifest data)
    {
        if(data.Schema!="kg4-access-source-pilot-v1" || data.Items.Length!=3 || data.Items.Select(i=>i.CatalogId).Distinct().Count()!=3 ||
            data.Items.Select(i=>i.Proof.NodeId).Distinct().Count()!=3 || data.HeldFeatures.ValueKind!=JsonValueKind.Array)
            throw new ArgumentException("Sai hợp đồng tập nghiên cứu tiếp cận.");
        foreach(var item in data.Items)
        {
            var p=item.Proof; var d=item.Draft;
            if(p.NodeId<=0 || p.NodeVersion<1 || p.ParkingWayId<=0 || p.ParkingWayVersion<1 || p.RoadWayId<=0 || p.RoadWayVersion<1 ||
                p.Highway is not ("service" or "tertiary") || !p.SharedNode || p.BindingVerified || p.NodeChangedAt>d.SourceCheckedAt || p.DatasetTimestamp>d.SourceCheckedAt ||
                d.EntityId!=Guid.Empty || d.SourceUrl!="https://www.openstreetmap.org/node/"+p.NodeId || d.Status!="unknown" || d.Mode!="unknown" || d.ConditionState!="unknown" ||
                d.Kind!="parking" || d.PositionRole!="parking" || d.WalkMinutes!=null || d.ValidFrom!=null || d.ValidTo!=null ||
                d.Latitude is <11.893 or >11.911 || d.Longitude is <108.428 or >108.455)
                throw new ArgumentException("Ứng viên phải giữ phạm vi nguồn; không suy ra quyền ô tô, đi bộ hoặc hiệu lực.");
            KgAccessReview.Validate(d with { EntityId=Guid.NewGuid() });
        }
    }
    public async Task<KgAccessSourceResult> Run(bool commit,CancellationToken ct,string? expectedHash=null)
    {
        access.RequireEditor(); var data=Load(); Validate(data);
        var rows=new List<KgAccessSourceRow>(); var stamps=new List<string>();
        foreach(var item in data.Items)
        {
            var entry=await legacy.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).SingleOrDefaultAsync(e=>e.Id==item.CatalogId,ct);
            var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==item.CatalogId,ct);
            if(entry==null || binding==null || !entry.IsActive || entry.Status!="approved" || !PlaceNameSearch.Matches(item.Name,entry.Location.Name,true))
                throw new ArgumentException("Danh tính nguồn không khớp danh mục đã duyệt; chưa nhập hồ sơ nào.");
            await review.RequireRoot(binding.EntityId,ct);
            rows.Add(new(item.CatalogId,item.Name,item.Proof,item.Draft with { EntityId=binding.EntityId },
                new[]{"identity_link_unverified","vehicle_permission_unknown","walking_duration_unknown","validity_unknown"}));
            stamps.Add(entry.Revision+"|"+entry.Status+"|"+entry.IsActive+"|"+binding.EntityId);
        }
        var hash=KgOntology.Hash(JsonSerializer.Serialize(new { Rows=rows,Stamps=stamps,Holds=data.HeldFeatures },KgAccessReview.Json));
        if(commit)
        {
            if(expectedHash!=hash) throw new DbUpdateConcurrencyException("Xem trước lại: nội dung hoặc danh tính đã thay đổi.");
            for(var i=0;i<rows.Count;i++)
            {
                var saved=await review.Submit(rows[i].Draft,ct);
                rows[i]=rows[i] with { VersionId=saved.VersionId,State=saved.State };
            }
        }
        return new(commit,hash,rows.ToArray(),0,data.HeldFeatures);
    }
    // Explicit geometry experiment. Never calls the eligibility-gated inspector with fabricated approvals.
    // Observations stay in the returned research report, not the KG's approved facts or planner cache.
    public async Task<KgAccessSourceProbe[]> Probe(CancellationToken ct)
    {
        var preview=await Run(false,ct); var results=new List<KgAccessSourceProbe>();
        foreach(var from in preview.Items)
        foreach(var to in preview.Items.Where(i=>i.CatalogId!=from.CatalogId))
        {
            KgRouteObservation? observation=null;
            if(provider.Mode=="car")
            {
                if(results.Count>0) await Task.Delay(1100,ct);
                var a=new KgAccessEndpoint("unknown",from.DataGaps,from.Draft.EntityId,Latitude:from.Draft.Latitude,Longitude:from.Draft.Longitude);
                var b=new KgAccessEndpoint("unknown",to.DataGaps,to.Draft.EntityId,Latitude:to.Draft.Latitude,Longitude:to.Draft.Longitude);
                observation=await provider.Fetch(a,b,ct);
            }
            results.Add(new(from.Name,to.Name,"unknown",false,observation,new[]{"geometry_probe_only","identity_link_unverified","vehicle_permission_unknown","last_mile_unknown","validity_unknown","not_live_traffic"}));
        }
        return results.ToArray();
    }
}
