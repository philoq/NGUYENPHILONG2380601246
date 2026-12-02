using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgDatanlaEvidence(KnowledgeGraphDbContext kg, TravelPlannerDbContext catalog,
    CatalogAccess access, AddressSourceClient sources, IConfiguration config)
{
    private const string Key = "datanla-evidence-v1";
    private const string SourceKey = "internal:datanla-evidence";
    private const int CatalogId = 7;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private bool Enabled => config.GetValue("KnowledgeGraph:DatanlaEvidence:Enabled", true);

    public async Task<object> Read(CancellationToken ct)
    {
        access.RequireEditor();
        var state = await kg.ScheduleStates.AsNoTracking().SingleOrDefaultAsync(s => s.Key == Key, ct);
        DatanlaEvidenceReport? report = null;
        DateTime? recordedAt = null;
        if (state?.LastJobId is Guid versionId)
        {
            var version = await (from v in kg.DocumentVersions.AsNoTracking()
                join d in kg.Documents on v.DocumentId equals d.Id
                join s in kg.Sources on d.SourceId equals s.Id
                join p in kg.Policies on v.PolicyId equals p.Id
                where v.Id == versionId && s.SourceKey == SourceKey && p.SourceId == s.Id &&
                    p.Status == "approved" && p.AllowDisplay && p.AllowStoreContent &&
                    (p.ExpiresAt == null || p.ExpiresAt > DateTime.UtcNow) &&
                    !kg.Policies.Any(newer => newer.SourceId == s.Id && newer.RecordedAt > p.RecordedAt)
                select v).SingleOrDefaultAsync(ct);
            if (version != null && KgRetentionContent.Available(version) && version.ContentJson is { } content)
            {
                report = JsonSerializer.Deserialize<DatanlaEvidenceReport>(content, Json);
                recordedAt = version.RecordedAt;
            }
        }
        return new { Enabled, Status = state?.Outcome ?? "not_run", CheckedAt = state?.LastSuccessAt,
            RecordedAt = recordedAt, Error = state?.LastBlockCode, Report = report };
    }

    public async Task<string> Enqueue(CancellationToken ct)
    {
        access.RequireEditor();
        if (!Enabled || !config.GetValue<bool>("KnowledgeGraph:IngestionEnabled"))
            throw new InvalidOperationException("Worker hoặc tác vụ Datanla đang tắt.");
        await Target(ct);
        return await Update(async state =>
        {
            var now = DateTime.UtcNow;
            if (state.Outcome is "queued" or "running") return state.Outcome;
            if (state.NextDueAt > now) return "cooldown";
            state.Outcome = "queued";
            state.LastTickAt = now;
            state.Cursor = access.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            state.Revision = Guid.NewGuid().ToString("N");
            await kg.SaveChangesAsync(ct);
            return state.Outcome;
        }, ct);
    }

    public async Task ExecuteNext(CancellationToken ct)
    {
        if (!Enabled) return;
        var due = await kg.ScheduleStates.AsNoTracking().AnyAsync(s => s.Key == Key &&
            (s.Outcome == "queued" || s.Outcome == "running" && s.NextDueAt <= DateTime.UtcNow), ct);
        if (!due) return;
        var claim = await Update(async state =>
        {
            var now = DateTime.UtcNow;
            if (state.Outcome != "queued" && (state.Outcome != "running" || state.NextDueAt > now)) return (string?)null;
            state.Outcome = "running";
            state.LastTickAt = now;
            state.NextDueAt = now.AddMinutes(2);
            state.LastBlockCode = null;
            state.Revision = Guid.NewGuid().ToString("N");
            await kg.SaveChangesAsync(ct);
            return state.Revision;
        }, ct);
        if (claim == null) return;

        DatanlaEvidenceReport? report = null;
        DateTime? retryAt = null;
        string? error = null;
        try
        {
            var target = await Target(ct);
            var observations = new List<DatanlaObservation>();
            var checks = new List<DatanlaSourceCheck>();
            foreach (var url in DatanlaEvidenceParser.Urls)
            {
                var fetch = await sources.FetchDatanla(url, ct);
                if (fetch.RetryAt > (retryAt ?? DateTime.MinValue)) retryAt = fetch.RetryAt;
                if (fetch.Html == null)
                {
                    checks.Add(new(url, fetch.Error ?? "unavailable"));
                    continue;
                }
                try
                {
                    var parsed = DatanlaEvidenceParser.Parse(url, fetch.Html);
                    observations.AddRange(parsed);
                    checks.Add(new(url, parsed.Length == 0 ? "structure_unrecognized" : "read"));
                }
                catch (Exception ex) when (ex is JsonException or RegexMatchTimeoutException)
                {
                    checks.Add(new(url, "structure_unrecognized"));
                }
            }
            if (target != await Target(ct)) throw new InvalidOperationException("Danh tính Datanla đã thay đổi.");
            report = new(CatalogId, target, checks.ToArray(), DatanlaEvidenceParser.Findings(observations));
            if (observations.Count == 0) error = "sources_unavailable";
        }
        catch (InvalidOperationException)
        {
            error = "catalog_identity_unavailable";
        }

        await Update(async state =>
        {
            if (state.Revision != claim) return false;
            var now = DateTime.UtcNow;
            if (report != null && Enabled)
            {
                state.LastJobId = await SaveReport(report, state, now, ct);
                if (error == null) state.LastSuccessAt = now;
            }
            state.Outcome = !Enabled ? "disabled" : error != null ? "failed"
                : report!.Sources.All(s => s.Status == "read") ? "completed" : "partial";
            state.LastBlockCode = error;
            state.LastTickAt = now;
            state.NextDueAt = retryAt > now.AddMinutes(5) ? retryAt.Value : now.AddMinutes(5);
            state.Revision = Guid.NewGuid().ToString("N");
            await kg.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    private async Task<Guid> Target(CancellationToken ct)
    {
        var entry = await catalog.LocationCatalogEntries.AsNoTracking().Where(e => e.Id == CatalogId &&
            e.IsActive && e.Status == "approved" && e.CityKey == "dalat" && e.Kind == "attraction")
            .Select(e => e.Location.Name).SingleOrDefaultAsync(ct);
        if (entry == null || !PlaceNameSearch.Matches(entry, "Thác Datanla", true))
            throw new InvalidOperationException("Danh mục chưa có Datanla đã đối chiếu.");
        var ids = await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities on b.EntityId equals e.Id
            where b.LegacyId == CatalogId && b.LegacyTable == "LocationCatalogEntries" &&
                e.TypeCode == "Place" && e.Lifecycle == "active" && e.Visibility == "public"
            select e.Id).Take(2).ToArrayAsync(ct);
        return ids.Length == 1 ? ids[0] : throw new InvalidOperationException("Danh tính Datanla không xác định duy nhất.");
    }

    private async Task<Guid> SaveReport(DatanlaEvidenceReport report, KgScheduleState state, DateTime now, CancellationToken ct)
    {
        var source = await kg.Sources.SingleOrDefaultAsync(s => s.SourceKey == SourceKey, ct);
        if (source == null)
        {
            source = new() { SourceKey = SourceKey, Publisher = "Travel Planner review", SourceType = "internal_review", CreatedAt = now };
            kg.Add(source);
        }
        var policy = await kg.Policies.Where(p => p.SourceId == source.Id).OrderByDescending(p => p.RecordedAt).FirstOrDefaultAsync(ct);
        if (policy == null)
        {
            policy = new() { SourceId = source.Id, Version = Key, Status = "approved", AllowStoreMetadata = true,
                AllowStoreContent = true, AllowDisplay = true, RecordedAt = now,
                RightsBasis = "Internal review of limited public factual fields and source links. No HTML retention, publication or AI use." };
            kg.Add(policy);
        }
        if (policy.Status != "approved" || !policy.AllowStoreContent || !policy.AllowDisplay || policy.ExpiresAt <= now)
            throw new InvalidOperationException("Chính sách bằng chứng Datanla đã thay đổi.");
        var doc = await kg.Documents.SingleOrDefaultAsync(d => d.SourceId == source.Id && d.DocumentKey == Key, ct);
        if (doc == null)
        {
            doc = new() { SourceId = source.Id, DocumentKey = Key, CanonicalUrl = "urn:travelplanner:" + Key, CreatedAt = now };
            kg.Add(doc);
        }
        var payload = JsonSerializer.Serialize(report, Json);
        var hash = KgOntology.Hash(payload);
        if (state.ConfigurationHash == hash && state.LastJobId is Guid previousId &&
            await kg.DocumentVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == previousId && v.DocumentId == doc.Id, ct) is { } previous &&
            KgRetentionContent.Available(previous))
            return previous.Id;
        state.ConfigurationHash = hash;
        var duplicate = await kg.DocumentVersions.AsNoTracking().SingleOrDefaultAsync(v => v.DocumentId == doc.Id && v.ContentHash == hash, ct);
        if (duplicate != null && KgRetentionContent.Available(duplicate)) return duplicate.Id;
        // The canonical hash stays stable during review. A fresh retention window is needed after expiry.
        if (duplicate != null)
        {
            var refreshed = JsonSerializer.SerializeToNode(report, Json)!.AsObject();
            refreshed["retentionCycle"] = now;
            payload = refreshed.ToJsonString(Json);
            hash = KgOntology.Hash(payload);
        }
        var run = new KgImportRun { Kind = "datanla_evidence", ActorKey = "user:" + state.Cursor,
            ContractVersion = KgOntology.Default.Version, Status = "completed", StartedAt = now, CompletedAt = now, RecordsImported = 1 };
        var version = new KgDocumentVersion { DocumentId = doc.Id, PolicyId = policy.Id, ImportRunId = run.Id,
            ContentJson = payload, ContentHash = hash, RecordedAt = now, RetentionDeadline = now.AddDays(7) };
        kg.AddRange(run, version);
        return version.Id;
    }

    private async Task<T> Update<T>(Func<KgScheduleState, Task<T>> action, CancellationToken ct) =>
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            kg.ChangeTracker.Clear();
            await using var tx = await kg.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (kg.Database.IsSqlServer())
                await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:DatanlaEvidence',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=5000; IF @r<0 THROW 51000,'Datanla worker is busy.',1;", ct);
            var state = await kg.ScheduleStates.SingleOrDefaultAsync(s => s.Key == Key, ct);
            if (state == null)
            {
                state = new() { Key = Key, NextDueAt = DateTime.UtcNow };
                kg.Add(state);
            }
            var result = await action(state);
            await tx.CommitAsync(ct);
            return result;
        });
}
