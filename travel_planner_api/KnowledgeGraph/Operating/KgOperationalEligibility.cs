using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgOperationalCheck(string Status, string[] Reasons, Guid[] AssertionIds, Guid[] EvidenceIds,
    string RuleVersion = "kg4-eligibility-v1");

// Valid means eligible evidence for this field/use only. It does NOT mean a visit fits the schedule/budget.
public sealed record KgFactUseContext(DateTimeOffset At, DateTimeOffset CheckedAt, DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo, bool Active, bool Public, bool Reviewed, string EvidenceStatus, string KnowledgeClass,
    bool HasSupportingEvidence, bool HasRefutation, bool PolicyApproved, bool AllowStore, bool AllowUse,
    DateTimeOffset? PolicyExpiresAt, TimeSpan MaxAge);

public static class KgFactUsePolicy
{
    public static KgOperationalCheck Evaluate(KgFactUseContext c, Guid assertionId, Guid[] evidenceIds, DateTimeOffset now)
    {
        var reasons = new List<string>();
        if (!c.Active) return new("invalid", new[] { "retired_or_superseded" }, new[] { assertionId }, evidenceIds);
        if (!c.Public) reasons.Add("control_only");
        if (!c.Reviewed) reasons.Add("operational_review_required");
        if (c.EvidenceStatus != "supported" || !c.HasSupportingEvidence || evidenceIds.Length == 0) reasons.Add("insufficient_evidence");
        if (c.HasRefutation || c.EvidenceStatus == "conflicting") reasons.Add("source_conflict");
        if (c.KnowledgeClass != "sourced") reasons.Add("not_sourced_fact");
        if (!c.PolicyApproved || !c.AllowStore || !c.AllowUse || c.PolicyExpiresAt <= now || c.PolicyExpiresAt <= c.At)
            reasons.Add("source_use_not_allowed");
        if (c.CheckedAt > now || now - c.CheckedAt > c.MaxAge) reasons.Add("stale_or_future_check");
        if (c.ValidFrom == null || c.ValidTo == null) reasons.Add("validity_unknown");
        else if (c.ValidTo <= c.ValidFrom) reasons.Add("invalid_validity");
        else if (c.At < c.ValidFrom || c.At >= c.ValidTo) return new("invalid", new[] { "outside_validity" }, new[] { assertionId }, evidenceIds);
        return new(reasons.Count == 0 ? "valid" : "unknown", reasons.ToArray(), new[] { assertionId }, evidenceIds);
    }
}

public sealed class KgOperationalEligibility(KnowledgeGraphDbContext kg, CatalogAccess access)
{
    public async Task<object> Inspect(Guid id, DateTimeOffset at, string purpose, CancellationToken ct)
    {
        access.RequireEditor();
        if (purpose is not ("display" or "model_inference")) throw new ArgumentException("Mục đích phải là display hoặc model_inference.");
        var entity = await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy thực thể KG.");
        if (entity.Visibility == "private") throw new UnauthorizedAccessException("Không đọc dữ liệu riêng tư qua dịch vụ KG công khai.");
        var current = await kg.Assertions.AsNoTracking().Where(a => a.SubjectId == id && a.RecordedTo == null).Take(501).ToListAsync(ct);
        if (current.Count > 500) throw new InvalidOperationException("Quá nhiều khẳng định cho một thực thể; cần truy vấn có phân trang theo ngữ cảnh.");
        var predicates = new Dictionary<string, (string Predicate, int Hours)> {
            ["hours"] = ("HAS_OPENING_SCHEDULE",720), ["price"] = ("PRICED_BY",336),
            ["access"] = ("HAS_ACCESS_POINT",2160), ["admission"] = ("HAS_ADMISSION_POLICY",720),
            ["operation"] = ("HAS_OPERATIONAL_STATUS",168), ["routeOrigin"] = ("ROUTE_FROM",24),
            ["routeDestination"] = ("ROUTE_TO",24), ["routeMode"] = ("USING_MODE",24)
        };
        var fields = new Dictionary<string, object>();
        var now = DateTimeOffset.UtcNow;
        foreach (var (name, spec) in predicates)
        {
            var checks = new List<KgOperationalCheck>();
            foreach (var fact in current.Where(a => a.PredicateCode == spec.Predicate))
            {
                var proofs = await (from link in kg.AssertionEvidence.AsNoTracking()
                                    join evidence in kg.Evidence.AsNoTracking() on link.EvidenceId equals evidence.Id
                                    join document in kg.DocumentVersions.AsNoTracking() on evidence.DocumentVersionId equals document.Id
                                    join sourceDocument in kg.Documents.AsNoTracking() on document.DocumentId equals sourceDocument.Id
                                    join policy in kg.Policies.AsNoTracking() on document.PolicyId equals policy.Id
                                    join run in kg.ImportRuns.AsNoTracking() on document.ImportRunId equals run.Id
                                    where link.AssertionId == fact.Id
                                    select new { link.Relation, evidence.Id, document.FetchedAt, document.LegacyReviewedOn,
                                        document.RecordedAt, document.ContentJson, document.RetentionDeadline, RunKind=run.Kind, Policy = policy, SourceMatches = policy.SourceId == sourceDocument.SourceId }).ToListAsync(ct);
                var review = await kg.ReviewDecisions.AsNoTracking().AnyAsync(r => r.AssertionId == fact.Id && r.Action == "approve_operational_v1" &&
                    r.PolicyVersion == "kg4-eligibility-v1" && r.ActorKey != "", ct);
                var target = fact.ObjectId.HasValue ? await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == fact.ObjectId, ct) : null;
                DateTimeOffset? observedAt = null;
                if (fact.PredicateCode == "HAS_OPERATIONAL_STATUS")
                { var observation = await kg.OperationalStatuses.AsNoTracking().SingleOrDefaultAsync(s => s.EntityId == fact.ObjectId, ct); if(observation!=null) observedAt=Utc(observation.ObservedAt); }
                var incomplete = false;
                if (target?.TypeCode == "OpeningSchedule")
                {
                    var calendar = await kg.OpeningSchedules.AsNoTracking().SingleOrDefaultAsync(s => s.EntityId == target.Id, ct);
                    incomplete = calendar == null || await kg.OpeningWindows.CountAsync(w => w.OwnerEntityId == target.Id, ct) != calendar.WindowCount;
                }
                if(target?.TypeCode=="PriceOffer" && target.ContractVersion==KgPricingContract.Version)
                {
                    var terms=await kg.PriceTerms.AsNoTracking().SingleOrDefaultAsync(t=>t.EntityId==target.Id,ct);
                    incomplete=terms==null || terms.ScopeEntityId!=fact.SubjectId ||
                        await kg.PriceComponents.CountAsync(c=>c.PriceEntityId==target.Id,ct)!=terms.ComponentCount ||
                        await kg.Assertions.CountAsync(a=>a.SubjectId==target.Id && a.PredicateCode=="HAS_ELIGIBILITY" && a.RecordedTo==null,ct)!=terms.EligibilityCount;
                }
                if (incomplete) { checks.Add(new("unknown", new[] { "incomplete_typed_payload" }, new[] { fact.Id }, Array.Empty<Guid>())); continue; }
                if(proofs.Any(p=>p.RetentionDeadline<=now.UtcDateTime || p.ContentJson==null))checks.Add(new("invalid",new[]{"source_content_expired_or_erased"},new[]{fact.Id},proofs.Select(p=>p.Id).ToArray()));
                else if (proofs.Count == 0) checks.Add(new("unknown", new[] { "insufficient_evidence" }, new[] { fact.Id }, Array.Empty<Guid>()));
                else
                {
                    // Conservative: every cited proof/policy must be usable. No picking the convenient source.
                    var outcomes = proofs.Select(p => KgFactUsePolicy.Evaluate(new(at, CheckedAt(p.RunKind,p.ContentJson,p.FetchedAt,p.LegacyReviewedOn,p.RecordedAt,observedAt),
                        fact.ValidFrom.HasValue ? Utc(fact.ValidFrom.Value) : null, fact.ValidTo.HasValue ? Utc(fact.ValidTo.Value) : null,
                        entity.Lifecycle == "active" && target?.Lifecycle == "active", entity.Visibility == "public" && target?.Visibility == "public",
                        review && fact.ReviewState == "validated", fact.EvidenceStatus, fact.KnowledgeClass,
                        p.Relation == "supports", proofs.Any(x => x.Relation == "refutes"), p.SourceMatches && p.Policy.Status == "approved",
                        p.Policy.AllowStoreMetadata, purpose == "display" ? p.Policy.AllowDisplay : p.Policy.AllowModelInference,
                        p.Policy.ExpiresAt.HasValue ? Utc(p.Policy.ExpiresAt.Value) : null, TimeSpan.FromHours(spec.Hours)), fact.Id,
                        proofs.Select(x => x.Id).ToArray(), now)).ToArray();
                    checks.Add(new(outcomes.Any(x => x.Status == "invalid") ? "invalid" : outcomes.All(x => x.Status == "valid") ? "valid" : "unknown",
                        outcomes.SelectMany(x => x.Reasons).Distinct().ToArray(), new[] { fact.Id }, proofs.Select(x => x.Id).ToArray()));
                }
            }
            // Eligibility alone cannot arbitrate simultaneous claims or validate related facts; KG-4.2+ evaluates them.
            fields[name] = new { Status = checks.Count == 0 ? "unknown" : checks.Count == 1 ? checks[0].Status : "unknown",
                Reasons = checks.Count == 0 ? new[] { "missing_fact" } : checks.Count > 1 ? new[] { "multiple_claims_require_resolution" } : checks[0].Reasons,
                Assertions = checks, Scope = "evidence_eligibility_only" };
        }
        return new { EntityId = id, EvaluatedAt = now, RequestedAt = at, Purpose = purpose, RuleVersion = "kg4-eligibility-v1",
            Fields = fields, VisitValidation = "not_evaluated", Message = "KG-4.1 chỉ kiểm tra điều kiện bằng chứng; chưa kiểm tra lịch mở cửa, tổng giá hoặc khả năng đi tuyến." };
    }
    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));
    private static DateTimeOffset CheckedAt(string kind,string? json,DateTime? fetched,DateOnly? reviewed,DateTime recorded,DateTimeOffset? observedAt)
    {
        var checkedAt=Utc(fetched ?? (reviewed.HasValue?reviewed.Value.ToDateTime(TimeOnly.MinValue):recorded));
        if(kind is "operating_proposal" or "access_proposal") { using var content=System.Text.Json.JsonDocument.Parse(json!); checkedAt=content.RootElement.GetProperty("sourceCheckedAt").GetDateTimeOffset(); }
        return observedAt.HasValue && observedAt<checkedAt ? observedAt.Value : checkedAt;
    }
}
