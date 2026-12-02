using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgQualityQueueRow(Guid Id,int CatalogId,string Name,string CatalogRevision,DateTime CreatedAt,
    string[] Issues,string[] Actions,string State,string RecordedState,int Attempt,DateTime? RetryAt,Guid? StagingRunId,
    KgQualityAttemptBody? Findings,bool Historical=false,KgSupplementDifferenceSummary? Difference=null);

public sealed partial class KgPlaceQualityService
{
    static readonly string[] ReviewableFields=["photon.housenumber","photon.street","photon.latitude","photon.longitude"];
    internal async Task<KgQualityQueueRow[]> CurrentReviewCandidates(CancellationToken ct)
    {
        access.RequireEditor();var tasks=(await History(ct)).DistinctBy(t=>t.CatalogId).ToArray();var result=new List<KgQualityQueueRow>();
        foreach(var task in tasks)
        {
            var attempt=await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>a.TaskId==task.Id).OrderByDescending(a=>a.Number).FirstOrDefaultAsync(ct);
            if(attempt==null || attempt.State is not ("needs_review" or "unchanged"))continue;
            if(KgOntology.Hash(attempt.PayloadJson)!=attempt.PayloadHash)throw new InvalidDataException("Lượt đối chiếu không khớp hash.");
            var row=await Assess(task,attempt,ct);if(row.State=="needs_review")result.Add(row);
        }
        return result.OrderBy(r=>r.CatalogId).ToArray();
    }
    static bool CatalogChanged(OsmSupplementTarget a,OsmSupplementTarget b)=>Hash(a with{WikidataIds=[]})!=Hash(b with{WikidataIds=[]});
    async Task<KgPlaceQualityTask[]> History(CancellationToken ct)
    {
        var rows=await kg.PlaceQualityTasks.AsNoTracking().OrderByDescending(t=>t.CreatedAt).ThenByDescending(t=>t.Id).Take(2001).ToArrayAsync(ct);
        if(rows.Length>2000)throw new InvalidOperationException("Cần phân vùng lịch sử trước khi vượt 2000 tác vụ thí điểm.");
        if(rows.Select(t=>t.CatalogId).Distinct().Count()>200)throw new InvalidOperationException("Cần phân vùng hàng đợi trước khi vượt 200 địa điểm.");
        return rows;
    }
    static bool EqualValue(string field,string? a,string? b)
    {
        return KgSupplementDifferences.Equal(field,a,b);
    }
    static string? Value(OsmSupplementTarget target,string field)=>field switch{
        "photon.housenumber"=>target.HouseNumber,"photon.street"=>target.Street,
        "photon.latitude"=>target.Latitude?.ToString("R",CultureInfo.InvariantCulture),
        "photon.longitude"=>target.Longitude?.ToString("R",CultureInfo.InvariantCulture),_=>null};
    async Task<string[]> PendingFields(OsmSupplementTarget target,KgSupplementChange[] changes,CancellationToken ct)
    {
        var different=changes.Where(c=>ReviewableFields.Contains(c.Field) && !string.IsNullOrWhiteSpace(c.Proposed) && !EqualValue(c.Field,Value(target,c.Field),c.Proposed)).ToArray();
        if(different.Length==0)return [];
        KgCatalogSupplementField[] accepted=[];
        if(review!=null)
        {
            try{accepted=await review.Project(target,await KgPhotonPolicy.Require(kg,Now,ct),ct);}
            catch(InvalidOperationException){ /* No current source rights: never reuse an old approval. */ }
        }
        var lat=accepted.FirstOrDefault(f=>f.Field=="photon.latitude" && f.Readable);
        var lon=accepted.FirstOrDefault(f=>f.Field=="photon.longitude" && f.Readable);
        var paired=lat!=null && lon!=null && lat.BatchId==lon.BatchId;
        return different.Where(c=>!accepted.Any(f=>f.Field==c.Field && f.Readable &&
            (c.Field is not ("photon.latitude" or "photon.longitude") || paired) && EqualValue(c.Field,f.Value,c.Proposed)))
            .Select(c=>c.Field).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
    async Task<KgQualityQueueRow> Assess(KgPlaceQualityTask task,KgPlaceQualityAttempt? attempt,CancellationToken ct,bool historical=false)
    {
        var body=Body(task);var stored=attempt?.State??"pending";var state=historical?"superseded":stored;
        var findings=attempt==null?null:JsonSerializer.Deserialize<KgQualityAttemptBody>(attempt.PayloadJson);
        var issues=body.Issues;var codes=findings?.Findings.ToList()??new List<string>();var fields=findings?.ProposedFields??[];
        KgSupplementDifferenceSummary? difference=null;
        if(!historical)
        {
            try
            {
                var current=await previews.Target(task.CatalogId,ct);
                var reviewed=await db.LocationCatalogEntries.Where(e=>e.Id==task.CatalogId).Select(e=>e.SourceReviewedOn).SingleAsync(ct);
                issues=Classify(current,reviewed,Now);
                if(Hash(current)!=Hash(body.Target))
                {state=CatalogChanged(current,body.Target)?"catalog_changed":"evidence_changed";codes.Add(state=="catalog_changed"?"catalog_changed_rescan_required":"evidence_context_changed_rescan_required");fields=[];}
                else if(attempt?.StagingRunId is Guid id)
                {
                    var staged=JsonSerializer.SerializeToElement(await staging.Read(id,ct));
                    if(!staged.GetProperty("Readable").GetBoolean()){state="evidence_unavailable";codes.Add("source_evidence_unreadable");fields=[];}
                    else
                    {
                        var snapshot=staged.GetProperty("Report").Deserialize<KgSupplementRunBody>()!.Snapshot;
                        if(Hash(snapshot.Target)!=Hash(current)){state="evidence_changed";codes.Add("evidence_changed_retry_required");fields=[];}
                        else
                        {
                            difference=KgSupplementDifferences.Explain(current,snapshot.Comparison);
                            var proposals=staged.GetProperty("Proposals").EnumerateArray().ToArray();
                            if(proposals.Any(p=>p.GetProperty("State").GetString()=="held_conflict"))issues=issues.Append("source_identity_conflict").ToArray();
                            if(proposals.Any(p=>p.GetProperty("State").GetString()=="held_ambiguous"))issues=issues.Append("source_candidates_ambiguous").ToArray();
                            var candidate=proposals.Length==1 && proposals[0].GetProperty("State").GetString()=="pending_review" && snapshot.Comparison.State=="review_candidate";
                            if(candidate && stored is "needs_review" or "unchanged")
                            {
                                fields=await PendingFields(current,proposals[0].GetProperty("Body").Deserialize<KgSupplementProposalBody>()!.Changes,ct);
                                if(fields.Length==0){state="unchanged";codes.Remove("single_candidate_review_required");codes.Add("no_new_fields_to_review");}
                                else state="needs_review";
                            }
                        }
                    }
                }
                if(state=="obsolete")state=codes.Contains("catalog_no_longer_eligible") || codes.Contains("catalog_changed_rescan_required")?"catalog_changed":"evidence_changed";
            }
            catch(KeyNotFoundException){state="catalog_changed";codes.Add("catalog_no_longer_eligible");fields=[];}
            catch(InvalidDataException){state="evidence_unavailable";codes.Add("evidence_integrity_failed");fields=[];}
        }
        return new(task.Id,task.CatalogId,body.Target.Name,task.CatalogRevision,task.CreatedAt,issues,body.Actions,state,stored,attempt?.Number??0,
            historical?null:attempt?.RetryAt,attempt?.StagingRunId,findings==null?null:findings with{Findings=codes.Distinct().ToArray(),ProposedFields=fields},historical,difference);
    }
}
