using System.Text.Json;
using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgAddressDiscoveryCandidate(int CatalogId,string Name,string[] Gaps,bool Supported,bool Due,DateTime? NextAt,string? LastState,int Attempt,string[] SourceIds,string WaitReason="none");
public sealed partial class KgAddressDiscovery
{
    readonly AddressSourceRegistry registry=new(config);
    public async Task<object> Sources(CancellationToken ct=default)
    {
        access.RequireEditor();ct.ThrowIfCancellationRequested();var profile=registry.Read();
        return new{Enabled,Policy,RegistryHash=profile.Hash,MaxBatch=3,profile.RefreshMinutes,profile.MaxAttempts,Sources=profile.Sources,AutomaticWrite=false};
    }
    async Task<KgAddressDiscoveryCandidate[]> Candidates(AddressSourceProfile profile,CancellationToken ct)
    {
        var taskIds=await kg.PlaceQualityTasks.AsNoTracking().Select(t=>t.CatalogId).Distinct().OrderBy(id=>id).Take(201).ToArrayAsync(ct);
        if(taskIds.Length>200)throw new InvalidOperationException("Cần phân vùng danh mục trước khi vượt 200 địa điểm thí điểm.");
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>taskIds.Contains(e.Id) && e.IsActive && e.Status=="approved" && e.CityKey=="dalat").OrderBy(e=>e.Id).ToArrayAsync(ct);
        var approvedReader=new KgApprovedPlaceFields(kg,previews,new KgSupplementReview(kg,db,access,previews,config,clock),config,clock);
        var effective=await approvedReader.Resolve(entries,ct);
        var all=kg.AddressDiscoveryRuns.AsNoTracking();
        var latest=await all.Where(r=>taskIds.Contains(r.CatalogId) && r.Id==all.Where(other=>other.CatalogId==r.CatalogId).OrderByDescending(other=>other.CreatedAt).ThenByDescending(other=>other.Id).Select(other=>other.Id).First()).ToDictionaryAsync(r=>r.CatalogId,ct);
        var result=new List<KgAddressDiscoveryCandidate>();
        foreach(var entry in entries)
        {
            var gaps=new List<string>();
            if(string.IsNullOrWhiteSpace(entry.Location.Address))gaps.Add("missing_address");
            if(entry.VerificationScope=="name_only")gaps.Add("address_not_reviewed");
            var street=effective.TryGetValue(entry.Id,out var fields)?fields.Street:entry.Street;
            if(entry.Kind is "hotel" or "restaurant" or "cafe" && string.IsNullOrWhiteSpace(street))gaps.Add("missing_street");
            if(gaps.Count==0)continue;
            var sourceIds=profile.Sources.Where(s=>AddressSourceRegistry.Matches(s,entry.Location.Name,entry.Kind,entry.CityKey)).Select(s=>s.Id).ToArray();
            DateTime? next=null;var attempt=0;string? lastState=null;var waitReason="none";
            if(latest.TryGetValue(entry.Id,out var row))
            {
                if(KgOntology.Hash(row.PayloadJson)!=row.PayloadHash)throw new InvalidDataException("Biên bản tìm nguồn không khớp hash.");
                var body=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(row.PayloadJson)!;lastState=row.State;
                if(row.CatalogRevision==entry.Revision && body.Policy==Policy && body.RegistryHash==profile.Hash && body.Parser==AddressSourceParser.Version)
                {
                    attempt=body.Attempt;
                    waitReason=body.RetryAt!=null?"retry":"refresh";
                    next=body.RetryAt is DateTime retry && body.Attempt<profile.MaxAttempts?retry:
                        new[]{row.CreatedAt.AddMinutes(profile.RefreshMinutes),row.ExpiresAt}.Min();
                }
            }
            result.Add(new(entry.Id,entry.Location.Name,gaps.ToArray(),sourceIds.Length>0,Enabled && sourceIds.Length>0 && (next==null || next<=Now),next,lastState,attempt,sourceIds,waitReason));
        }
        return result.ToArray();
    }
    public async Task<object> Queue(CancellationToken ct=default)
    {
        access.RequireEditor();var profile=registry.Read();var candidates=await Candidates(profile,ct);
        return new{Enabled,Policy,RegistryHash=profile.Hash,MaxBatch=3,Total=candidates.Length,Due=candidates.Count(c=>c.Due),Waiting=candidates.Count(c=>c.Supported && !c.Due),Unsupported=candidates.Count(c=>!c.Supported),Items=candidates,AutomaticWrite=false};
    }
}
