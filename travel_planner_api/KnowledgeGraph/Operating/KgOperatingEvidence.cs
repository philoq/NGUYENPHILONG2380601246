using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgOperatingEvidence(KnowledgeGraphDbContext kg)
{
    public async Task<KgOperationalCheck> Check(KgAssertion fact,DateTimeOffset start,DateTimeOffset end,int maxAgeHours,CancellationToken ct,bool allowPlanningEstimate=false)
    {
        var root=await kg.Entities.AsNoTracking().SingleAsync(e=>e.Id==fact.SubjectId,ct);
        var target=await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==fact.ObjectId,ct);
        var proofs=await (from link in kg.AssertionEvidence.AsNoTracking()
            join evidence in kg.Evidence.AsNoTracking() on link.EvidenceId equals evidence.Id
            join doc in kg.DocumentVersions.AsNoTracking() on evidence.DocumentVersionId equals doc.Id
            join sourceDocument in kg.Documents.AsNoTracking() on doc.DocumentId equals sourceDocument.Id
            join policy in kg.Policies.AsNoTracking() on doc.PolicyId equals policy.Id
            join run in kg.ImportRuns.AsNoTracking() on doc.ImportRunId equals run.Id
            where link.AssertionId==fact.Id
            select new { link.Relation,evidence.Id,Doc=doc,Policy=policy,SourceMatches=sourceDocument.SourceId==policy.SourceId,run.Kind }).ToArrayAsync(ct);
        if(proofs.Length==0) return new("unknown",new[] { "insufficient_evidence" },new[] { fact.Id },Array.Empty<Guid>());
        var reviewed=await kg.ReviewDecisions.AnyAsync(r=>r.AssertionId==fact.Id && r.Action=="approve_operational_v1" &&
            r.PolicyVersion=="kg4-eligibility-v1" && r.ActorKey!="",ct);
        var outcomes=new List<KgOperationalCheck>(); var now=DateTimeOffset.UtcNow;
        foreach(var proof in proofs)
        {
            if(proof.Doc.RetentionDeadline<=now.UtcDateTime || proof.Doc.ContentJson==null)
            { outcomes.Add(new("invalid",new[]{"source_content_expired_or_erased"},new[]{fact.Id},new[]{proof.Id}));continue; }
            var checkedAt=Utc(proof.Doc.FetchedAt ?? (proof.Doc.LegacyReviewedOn.HasValue ? proof.Doc.LegacyReviewedOn.Value.ToDateTime(TimeOnly.MinValue) : proof.Doc.RecordedAt));
            if(proof.Kind is "operating_proposal" or "access_proposal")
            {
                using var content=JsonDocument.Parse(proof.Doc.ContentJson!);
                checkedAt=content.RootElement.GetProperty("sourceCheckedAt").GetDateTimeOffset();
            }
            else if(fact.PredicateCode is "PRICED_BY" or "HAS_ELIGIBILITY" && proof.Doc.FetchedAt==null && proof.Doc.LegacyReviewedOn==null)
            {
                if(!TryPriceCheckTime(proof.Doc.ContentJson,out checkedAt))
                { outcomes.Add(new("unknown",new[]{"source_check_time_unknown"},new[]{fact.Id},new[]{proof.Id})); continue; }
            }
            if(fact.PredicateCode=="HAS_OPERATIONAL_STATUS")
            { var observation=await kg.OperationalStatuses.AsNoTracking().SingleAsync(s=>s.EntityId==fact.ObjectId,ct); if(Utc(observation.ObservedAt)<checkedAt) checkedAt=Utc(observation.ObservedAt); }
            var c=new KgFactUseContext(start,checkedAt,fact.ValidFrom.HasValue?Utc(fact.ValidFrom.Value):null,fact.ValidTo.HasValue?Utc(fact.ValidTo.Value):null,
                root.Lifecycle=="active" && target?.Lifecycle=="active" && fact.RecordedTo==null,
                root.Visibility=="public" && target?.Visibility=="public",reviewed && fact.ReviewState=="validated",fact.EvidenceStatus,
                // Reuse source/review/time gates for an explicitly labelled estimate; calculator never labels it as verified price.
                allowPlanningEstimate && fact.PredicateCode=="PRICED_BY" && fact.KnowledgeClass=="planning_assumption" ? "sourced" : fact.KnowledgeClass,
                proof.Relation=="supports",proofs.Any(p=>p.Relation=="refutes"),proof.SourceMatches && proof.Policy.Status=="approved",
                proof.Policy.AllowStoreMetadata,proof.Policy.AllowDisplay,proof.Policy.ExpiresAt.HasValue?Utc(proof.Policy.ExpiresAt.Value):null,TimeSpan.FromHours(maxAgeHours));
            outcomes.Add(KgFactUsePolicy.Evaluate(c,fact.Id,proofs.Select(p=>p.Id).ToArray(),now));
            if(end>start) outcomes.Add(KgFactUsePolicy.Evaluate(c with { At=end.AddTicks(-1) },fact.Id,proofs.Select(p=>p.Id).ToArray(),now));
        }
        return new(outcomes.Any(x=>x.Status=="invalid")?"invalid":outcomes.All(x=>x.Status=="valid")?"valid":"unknown",
            outcomes.SelectMany(x=>x.Reasons).Distinct().ToArray(),new[] { fact.Id },proofs.Select(p=>p.Id).Distinct().ToArray());
    }
    private static DateTimeOffset Utc(DateTime value)=>new(DateTime.SpecifyKind(value,DateTimeKind.Utc));
    private static bool TryPriceCheckTime(string? json,out DateTimeOffset checkedAt)
    {
        checkedAt=default;
        try
        {
            using var doc=JsonDocument.Parse(json??"{}");
            return doc.RootElement.ValueKind==JsonValueKind.Object && doc.RootElement.TryGetProperty("sourceCheckedAt",out var value) &&
                value.ValueKind==JsonValueKind.String && value.TryGetDateTimeOffset(out checkedAt);
        }
        catch(JsonException) { return false; }
    }
}
