using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgOpsAlert(string Kind,string Id,string Code,DateTimeOffset? DueAt=null,int? CatalogId=null,string? DisplayName=null,string[]? Reasons=null);
public sealed record KgOpsOverview(string Version,DateTimeOffset CheckedAt,string Scope,bool CollectorConfigured,
    bool RecurringCollectionEnabled,bool AutomaticDeletionEnabled,Dictionary<string,int> Counts,
    int ReferenceScanLimit,bool ReferenceScanTruncated,KgOpsAlert[] Alerts,int AlertLimitPerKind,KgWorkerOverview? Worker=null,KgRecurringOverview? Recurring=null);
public sealed record KgWorkerOverview(string Status,DateTimeOffset? LastHeartbeatAt,DateTimeOffset? LastCycleCompletedAt,string? Outcome);
public sealed record KgRecurringOverview(bool ConfiguredEnabled,string? ConfigurationError,int IntervalMinutes,int BatchSize,string Scope,
    DateTimeOffset? LastTickAt,DateTimeOffset? LastEnqueuedAt,DateTimeOffset? LastSuccessAt,DateTimeOffset? NextDueAt,string Outcome,Guid? LastJobId,string? LastBlockCode);

// Metadata-only operational view. It cannot collect, publish, repair a projection or delete immutable evidence.
public sealed class KgOperations(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,IConfiguration config,TimeProvider? clock=null)
{
    public const string Version="kg64-operations-preview-v1";
    private static DateTimeOffset? Utc(DateTime? value)=>value.HasValue?new DateTimeOffset(DateTime.SpecifyKind(value.Value,DateTimeKind.Utc)):null;
    public static string QuarantineCode(string[] diagnostics)=>diagnostics.Contains("coordinate_outside_pilot_area")?"outside_pilot_scope":
        diagnostics.Contains("multiple_current_coordinates")?"coordinate_conflict":"source_quarantined";
    public async Task<KgOpsOverview> Read(CancellationToken ct=default)
    {
        access.RequireEditor();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(15));var token=budget.Token;
        var observed=(clock??TimeProvider.System).GetUtcNow();var now=observed.UtcDateTime;var cutoff=now.AddHours(-24);const int limit=20;const int scan=500;
        var counts=new Dictionary<string,int>();var alerts=new List<KgOpsAlert>();
        var failed=kg.IngestionJobs.AsNoTracking().Where(j=>j.Status=="failed" || j.Status=="completed_with_errors");
        var waiting=kg.IngestionJobs.AsNoTracking().Where(j=>j.Status=="retry_wait" && j.CompletedAt==null);
        var leases=kg.IngestionJobs.AsNoTracking().Where(j=>j.Status=="running" && j.CompletedAt==null && (j.LeaseExpiresAt==null || j.LeaseExpiresAt<=now));
        counts["jobs_failed"]=await failed.CountAsync(token);counts["jobs_backoff"]=await waiting.CountAsync(j=>j.NextAttemptAt>now,token);
        counts["jobs_retry_due"]=await waiting.CountAsync(j=>j.NextAttemptAt==null || j.NextAttemptAt<=now,token);counts["jobs_lease_expired"]=await leases.CountAsync(token);
        counts["fetch_429_24h"]=await kg.FetchAttempts.CountAsync(a=>a.CompletedAt>=cutoff && a.CompletedAt<=now && a.HttpStatus==429,token);
        counts["fetch_5xx_24h"]=await kg.FetchAttempts.CountAsync(a=>a.CompletedAt>=cutoff && a.CompletedAt<=now && a.HttpStatus>=500 && a.HttpStatus<600,token);
        counts["fetch_errors_24h"]=await kg.FetchAttempts.CountAsync(a=>a.CompletedAt>=cutoff && a.CompletedAt<=now && a.ErrorCode!=null,token);
        foreach(var j in await failed.OrderByDescending(j=>j.UpdatedAt).ThenBy(j=>j.Id).Take(limit).ToArrayAsync(token))alerts.Add(new("jobs",j.Id.ToString(),"job_failed"));
        foreach(var j in await leases.OrderBy(j=>j.CreatedAt).ThenBy(j=>j.Id).Take(limit).ToArrayAsync(token))alerts.Add(new("leases",j.Id.ToString(),"lease_expired",Utc(j.LeaseExpiresAt)));
        var expired=kg.DocumentVersions.AsNoTracking().Where(v=>v.RetentionDeadline<=now);
        counts["retention_expired"]=await expired.CountAsync(token);
        counts["retention_due_7d"]=await kg.DocumentVersions.CountAsync(v=>v.RetentionDeadline>now && v.RetentionDeadline<=now.AddDays(7),token);
        foreach(var v in await expired.OrderBy(v=>v.RetentionDeadline).ThenBy(v=>v.Id).Select(v=>new{v.Id,v.RetentionDeadline}).Take(limit).ToArrayAsync(token))alerts.Add(new("retention",v.Id.ToString(),"retention_expired",Utc(v.RetentionDeadline)));
        // A document is usable only under its own still-current unambiguous policy; do not fall back to older rights.
        var blocked=from v in kg.DocumentVersions.AsNoTracking() join p in kg.Policies.AsNoTracking() on v.PolicyId equals p.Id
            join d in kg.Documents.AsNoTracking() on v.DocumentId equals d.Id
            where p.SourceId!=d.SourceId || p.Status!="approved" || !p.AllowStoreMetadata || !p.AllowStoreContent || !p.AllowDisplay || p.RecordedAt>now || p.ExpiresAt<=now ||
                kg.Policies.Any(n=>n.SourceId==p.SourceId && n.Id!=p.Id && n.RecordedAt>=p.RecordedAt)
            select v.Id;
        counts["documents_policy_blocked"]=await blocked.CountAsync(token);
        var currentBlocked=blocked.Where(id=>kg.Assertions.Any(a=>a.RecordedTo==null && a.ReviewState=="validated" && a.EvidenceStatus=="supported" && a.KnowledgeClass=="sourced" &&
            kg.Entities.Any(e=>e.Id==a.SubjectId && e.Visibility=="public" && e.Lifecycle=="active") &&
            kg.AssertionEvidence.Any(l=>l.AssertionId==a.Id && l.Relation=="supports" && kg.Evidence.Any(f=>f.Id==l.EvidenceId && f.DocumentVersionId==id))));
        counts["documents_policy_blocked_current"]=await currentBlocked.CountAsync(token);
        foreach(var id in await currentBlocked.OrderBy(id=>id).Take(limit).ToArrayAsync(token))alerts.Add(new("policy",id.ToString(),"policy_blocked"));
        var latestQuarantine=kg.StagedEntities.AsNoTracking().Where(c=>c.Status=="quarantined" &&
            !kg.StagedEntities.Any(n=>n.SourceId==c.SourceId && n.ExternalId==c.ExternalId && n.CreatedAt>c.CreatedAt));
        counts["latest_quarantined"]=await latestQuarantine.CountAsync(token);
        var quarantined=await latestQuarantine.OrderBy(c=>c.CreatedAt).ThenBy(c=>c.Id).Take(limit).ToArrayAsync(token);
        var quarantineVersions=quarantined.Select(c=>c.DocumentVersionId).ToArray();
        var readable=await (from v in kg.DocumentVersions.AsNoTracking() join d in kg.Documents.AsNoTracking() on v.DocumentId equals d.Id
            join p in kg.Policies.AsNoTracking() on v.PolicyId equals p.Id
            where quarantineVersions.Contains(v.Id) && p.SourceId==d.SourceId && p.Status=="approved" && p.AllowStoreMetadata && p.AllowDisplay && p.RecordedAt<=now &&
                (!p.ExpiresAt.HasValue || p.ExpiresAt>now) && (!v.RetentionDeadline.HasValue || v.RetentionDeadline>now) &&
                !kg.Policies.Any(n=>n.SourceId==p.SourceId && n.Id!=p.Id && n.RecordedAt>=p.RecordedAt)
            select new{v.Id,d.SourceId}).ToArrayAsync(token);
        foreach(var c in quarantined)
        {
            var allowed=readable.Any(v=>v.Id==c.DocumentVersionId && v.SourceId==c.SourceId);string[] diagnostics=[];
            if(allowed)try{diagnostics=(JsonSerializer.Deserialize<string[]>(c.DiagnosticsJson)??[])
                .Where(x=>x is "coordinate_outside_pilot_area" or "multiple_current_coordinates" or "missing_address").Distinct().Take(3).ToArray();}catch(JsonException){}
            alerts.Add(new("review",c.Id.ToString(),QuarantineCode(diagnostics),DisplayName:allowed?c.Label:null,Reasons:diagnostics));
        }
        // Cross-context tables share SQL, but use a bounded technical link scan to avoid unsafe client joins.
        var links=await kg.SourceLinks.AsNoTracking().Where(l=>l.State=="active").OrderBy(l=>l.Id).Take(501).ToArrayAsync(token);
        var linkIds=links.Take(scan).Select(l=>l.CatalogId).ToArray();var entries=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>linkIds.Contains(c.Id)).ToArrayAsync(token);
        var bindings=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
            where b.LegacyTable=="LocationCatalogEntries" && linkIds.Contains(b.LegacyId) select new{b.LegacyId,e.Id,e.Lifecycle,e.Visibility}).ToArrayAsync(token);
        var drifts=links.Take(scan).Where(l=>!entries.Any(c=>c.Id==l.CatalogId && c.IsActive && c.Status=="approved" && c.Revision==l.CatalogRevision) ||
            bindings.Count(b=>b.LegacyId==l.CatalogId)!=1 || !bindings.Any(b=>b.LegacyId==l.CatalogId && b.Id==l.EntityId && b.Lifecycle=="active" && b.Visibility=="public")).ToArray();
        counts["projection_scanned"]=Math.Min(scan,links.Length);counts["projection_scan_truncated"]=links.Length>scan?1:0;counts["projection_needs_review"]=drifts.Length;
        foreach(var l in drifts.Take(limit))
        {
            var catalog=entries.SingleOrDefault(c=>c.Id==l.CatalogId);var bound=bindings.Where(b=>b.LegacyId==l.CatalogId).ToArray();
            var held=bound.Length==1 && bound[0].Id==l.EntityId && bound[0].Lifecycle=="active" && bound[0].Visibility=="control";
            alerts.Add(new("projection",l.Id.ToString(),held?"canonical_not_public":"projection_drift",CatalogId:l.CatalogId,DisplayName:catalog?.Location.Name));
        }
        // Parse only authorized internal review payloads, never external article/source content.
        var documents=await (from v in kg.DocumentVersions.AsNoTracking() join d in kg.Documents.AsNoTracking() on v.DocumentId equals d.Id
            join s in kg.Sources.AsNoTracking() on d.SourceId equals s.Id join p in kg.Policies.AsNoTracking() on v.PolicyId equals p.Id
            where s.SourceKey=="internal:operating-review" && p.SourceId==s.Id && p.Status=="approved" && p.AllowStoreMetadata && p.AllowStoreContent && p.AllowDisplay && p.RecordedAt<=now &&
                (!p.ExpiresAt.HasValue || p.ExpiresAt>now) && (!v.RetentionDeadline.HasValue || v.RetentionDeadline>now) &&
                !kg.Policies.Any(n=>n.SourceId==p.SourceId && n.Id!=p.Id && n.RecordedAt>=p.RecordedAt) &&
                kg.Assertions.Any(a=>a.RecordedTo==null && a.ReviewState=="validated" && a.EvidenceStatus=="supported" &&
                    kg.AssertionEvidence.Any(e=>e.AssertionId==a.Id && e.Relation=="supports" && kg.Evidence.Any(f=>f.Id==e.EvidenceId && f.DocumentVersionId==v.Id)))
            orderby v.Id select new{v.Id,v.ContentJson}).Distinct().OrderBy(v=>v.Id).Take(scan+1).ToArrayAsync(token);
        counts["references_scanned"]=Math.Min(scan,documents.Length);counts["references_evaluated"]=0;counts["references_stale"]=0;counts["references_due_7d"]=0;counts["references_invalid"]=0;
        foreach(var doc in documents.Take(scan))
        {
            KgOperatingDraft? draft=null;
            try{draft=JsonSerializer.Deserialize<KgOperatingDraft>(doc.ContentJson??"null",KgOperatingReview.Json);if(draft!=null)KgOperatingReview.Validate(draft);}
            catch(Exception ex)when(ex is JsonException or ArgumentException){draft=null;}
            if(draft==null || draft.SourceCheckedAt>observed){counts["references_invalid"]++;if(alerts.Count(a=>a.Kind=="references")<limit)alerts.Add(new("references",doc.Id.ToString(),"reference_invalid"));continue;}
            if(draft.ServiceScope is not ("visiting" or "reference_visiting" or "reference_experience") || draft.ReportedHours==null && !(draft.ReferenceFacts?.Length>0))continue;
            counts["references_evaluated"]++;
            var due=draft.SourceCheckedAt.AddDays(30);
            if(observed-draft.SourceCheckedAt>TimeSpan.FromDays(30)){counts["references_stale"]++;if(alerts.Count(a=>a.Kind=="references")<limit)alerts.Add(new("references",doc.Id.ToString(),"reference_stale",due));}
            else if(due<=observed.AddDays(7))counts["references_due_7d"]++;
        }
        var collector=config.GetValue<bool>("KnowledgeGraph:IngestionEnabled");var settings=KgRecurringOptions.Read(config);
        var worker=await kg.WorkerStates.AsNoTracking().SingleOrDefaultAsync(s=>s.Key=="wikidata-collector",token);
        var scheduled=await kg.ScheduleStates.AsNoTracking().SingleOrDefaultAsync(s=>s.Key==KgRecurringSchedule.Key,token);
        var lastSuccess=await (from j in kg.IngestionJobs.AsNoTracking() join r in kg.ImportRuns.AsNoTracking() on j.ImportRunId equals r.Id
            where r.ActorKey.StartsWith(KgRecurringSchedule.ActorPrefix) && j.Status=="completed" && j.CompletedAt<=now orderby j.CompletedAt descending select j.CompletedAt).FirstOrDefaultAsync(token);
        var status=!collector?"disabled":worker==null?"never_seen":worker.LastHeartbeatAt>now?"clock_invalid":worker.LastHeartbeatAt<now.AddMinutes(-2)?"stale":"recent";
        var workerView=new KgWorkerOverview(status,Utc(worker?.LastHeartbeatAt),Utc(worker?.LastCycleCompletedAt),worker?.Outcome);
        var scheduleView=new KgRecurringOverview(settings.Enabled,settings.Error,settings.IntervalMinutes,settings.BatchSize,settings.Scope,Utc(scheduled?.LastTickAt),Utc(scheduled?.LastEnqueuedAt),Utc(lastSuccess??scheduled?.LastSuccessAt),
            settings.Enabled?Utc(scheduled?.NextDueAt):null,scheduled?.Outcome??"not_run",scheduled?.LastJobId,scheduled?.LastBlockCode);
        return new(Version,observed,"all_configured_sources",collector,settings.Enabled && settings.Error==null,false,counts,scan,documents.Length>scan,alerts.ToArray(),limit,workerView,scheduleView);
    }
}
