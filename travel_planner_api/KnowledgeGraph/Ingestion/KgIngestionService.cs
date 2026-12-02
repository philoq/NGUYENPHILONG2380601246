using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgCollectRequest(int Limit = 30);

public sealed partial class KgIngestionService(KnowledgeGraphDbContext db, KnowledgeGraphService knowledge, CatalogAccess access,
    WikidataClient sourceClient, IConfiguration config)
{
    private bool Enabled => config.GetValue<bool>("KnowledgeGraph:IngestionEnabled");
    private static bool Finished(string state) => state is "completed" or "completed_with_errors" or "failed" or "cancelled";

    public object SourceInfo()
    {
        access.RequireEditor();
        return new { Enabled, Source = "Wikidata", SourceKey = WikidataClient.SourceKey, ScopeCode = WikidataClient.Scope,
            ScopeDescription = "Nhóm địa điểm du lịch liên kết với Đà Lạt trong Wikidata; không xác nhận địa giới hiện hành.",
            License = "CC0 structured data", LicenseUrl = "https://www.wikidata.org/wiki/Wikidata:Licensing",
            AccessPolicyUrl = "https://www.wikidata.org/wiki/Wikidata:Data_access", MaxItems = 30, ParserVersion = WikidataParser.Version,
            Fields = new[] { "name", "alias", "address", "coordinate", "instance_of" }, PublicationEnabled = false, CatalogPublicationAvailable = true,
            Warning = "Chỉ thu thập dữ liệu có cấu trúc. Không tải ảnh, bài viết Wikipedia hoặc website được liên kết; dữ liệu thiếu giữ nguyên là thiếu." };
    }

    public async Task<KgIngestionJob> Submit(KgCollectRequest request, CancellationToken ct)
    {
        access.RequireEditor();
        if (!Enabled) throw new InvalidOperationException("Bộ thu thập KG-2 chưa được bật trong cấu hình máy chủ.");
        if (request.Limit is < 1 or > 30) throw new ArgumentException("Mỗi đợt lấy từ 1 đến 30 địa điểm.");
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (db.Database.IsSqlServer()) await db.Database.ExecuteSqlRawAsync(
                "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WikidataSubmit',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'KG collection is busy.',1;", ct);
            var existing = await db.IngestionJobs.SingleOrDefaultAsync(j => j.CompletedAt == null && j.ScopeCode == WikidataClient.Scope &&
                db.Sources.Any(s => s.Id == j.SourceId && s.SourceKey == WikidataClient.SourceKey), ct);
            if (existing != null) { await transaction.CommitAsync(ct); return existing; }
            await knowledge.InitializeContract(ct);
            var now = DateTime.UtcNow;
            var source = await db.Sources.SingleOrDefaultAsync(s => s.SourceKey == WikidataClient.SourceKey, ct);
            if (source == null) { source = new() { SourceKey = WikidataClient.SourceKey, Publisher = "Wikidata community", SourceType = "structured_open_data", CreatedAt = now }; db.Sources.Add(source); }
            var policy = await db.Policies.SingleOrDefaultAsync(p => p.SourceId == source.Id && p.Version == WikidataClient.PolicyVersion, ct);
            if (policy == null)
            {
                policy = new() { SourceId = source.Id, Version = WikidataClient.PolicyVersion, Status = "approved", RecordedAt = now,
                    AllowFetch = true, AllowStoreMetadata = true, AllowStoreContent = true, AllowDisplay = true, AllowModelInference = true,
                    AllowEmbedding = true, AllowTraining = false,
                    RightsBasis = "CC0 structured data only: https://www.wikidata.org/wiki/Wikidata:Licensing ; API access: https://www.wikidata.org/wiki/Wikidata:Data_access . Reviewed 2026-10-25. Fixed API/query URLs, descriptive contact User-Agent, serial requests, maxlag and Retry-After. Excludes article text, media, linked websites and model training." };
                db.Policies.Add(policy);
            }
            await RequireCurrentPolicy(policy, source.Id, ct);
            var run = new KgImportRun { Kind = "wikidata_collection", ContractVersion = KgOntology.Default.Version, ActorKey = $"user:{access.UserId}", StartedAt = now };
            db.ImportRuns.Add(run);
            var job = new KgIngestionJob { SourceId = source.Id, PolicyId = policy.Id, ImportRunId = run.Id, RequestedBy = access.UserId,
                Limit = request.Limit, CreatedAt = now, UpdatedAt = now };
            db.IngestionJobs.Add(job); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return job;
        });
    }

    private static void RequirePolicy(KgSourcePolicy? policy, Guid sourceId)
    {
        if (policy == null || policy.SourceId != sourceId || policy.Version != WikidataClient.PolicyVersion || policy.Status != "approved" ||
            !policy.AllowFetch || !policy.AllowStoreMetadata || !policy.AllowStoreContent || policy.ExpiresAt <= DateTime.UtcNow)
            throw new InvalidOperationException("Wikidata source policy is not eligible.");
    }
    private async Task RequireCurrentPolicy(KgSourcePolicy? policy,Guid sourceId,CancellationToken ct)
    {
        RequirePolicy(policy,sourceId);
        if(policy!.RecordedAt>DateTime.UtcNow || await db.Policies.AnyAsync(p=>p.SourceId==sourceId && p.Id!=policy.Id && p.RecordedAt>=policy.RecordedAt,ct))
            throw new InvalidOperationException("Wikidata source policy has been superseded or is ambiguous.");
    }

    // Called by the worker/maintenance after the initiating editor's authority has been recorded.
    // No user-supplied URL or query is accepted here.
    public async Task<bool> ExecuteNext(CancellationToken ct)
    {
        if (!Enabled) return false;
        var now = DateTime.UtcNow;
        var ready = await db.IngestionJobs.AsNoTracking().Where(j => j.CompletedAt == null && j.ScopeCode == WikidataClient.Scope &&
            db.Sources.Any(s => s.Id == j.SourceId && s.SourceKey == WikidataClient.SourceKey) &&
            (j.Status == "queued" || j.Status == "retry_wait" || j.Status == "running" && j.LeaseExpiresAt <= now) &&
            (j.NextAttemptAt == null || j.NextAttemptAt <= now) && (j.LeaseExpiresAt == null || j.LeaseExpiresAt <= now))
            .OrderBy(j => j.CreatedAt).Select(j => j.Id).Take(1).ToListAsync(ct);
        if (ready.Count == 0) return false;
        var id = ready[0]; var token = Guid.NewGuid().ToString("N");
        if (db.Database.IsRelational())
        {
            var affected = await db.IngestionJobs.Where(j => j.Id == id && j.CompletedAt == null && (j.LeaseExpiresAt == null || j.LeaseExpiresAt <= now))
                .ExecuteUpdateAsync(set => set.SetProperty(j => j.LeaseToken, token).SetProperty(j => j.Revision, token)
                    .SetProperty(j => j.Status, "running").SetProperty(j => j.LeaseExpiresAt, now.AddMinutes(2)).SetProperty(j => j.UpdatedAt, now), ct);
            if (affected == 0) return false;
        }
        else
        {
            var claim = await db.IngestionJobs.FindAsync(new object[] { id }, ct);
            if (claim == null || claim.CompletedAt != null || claim.LeaseExpiresAt > now) return false;
            claim.LeaseToken = token; claim.Revision = token; claim.Status = "running"; claim.LeaseExpiresAt = now.AddMinutes(2); claim.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        db.ChangeTracker.Clear();
        var job = await db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == id, ct);
        if (job.ParserVersion != WikidataParser.Version) { await FailWithoutFetch(id, token, "parser_version_changed", ct); return true; }
        var policy = await db.Policies.AsNoTracking().SingleOrDefaultAsync(p => p.Id == job.PolicyId, ct);
        var creatorAllowed = config.GetSection("Catalog:EditorUserIds").GetChildren().Any(v => int.TryParse(v.Value, out var userId) && userId == job.RequestedBy);
        try { if (!creatorAllowed) throw new InvalidOperationException(); await RequireCurrentPolicy(policy, job.SourceId, ct); }
        catch (InvalidOperationException) { await FailWithoutFetch(id, token, "policy_or_authority_revoked", ct); return true; }
        var item = job.ManifestJson == null ? null : await db.IngestionItems.AsNoTracking().Where(i => i.JobId == id && i.Status == "pending").OrderBy(i => i.Sequence).FirstOrDefaultAsync(ct);
        if (job.ManifestJson != null && item == null) { await CompleteIfOwned(id, token, ct); return true; }
        var url = item == null ? WikidataClient.DiscoveryUrl(job.Limit) : WikidataClient.EntityUrl(item.ExternalId);
        WikidataFetch fetched;
        try { fetched = await sourceClient.Fetch(url, item == null ? "wikidata_discovery" : "wikidata_json", ct); }
        catch (InvalidOperationException) { await FailWithoutFetch(id, token, "source_configuration_invalid", ct); return true; }
        IReadOnlyList<string>? manifest = null; ParsedWikidataEntity? parsed = null;
        if (fetched.ErrorCode == null)
        {
            try
            {
                if (item == null) manifest = WikidataParser.Discovery(fetched.Body!, job.Limit);
                else
                {
                    parsed = WikidataParser.Parse(fetched.Body!, item.ExternalId);
                    foreach (var fact in parsed.Facts)
                    {
                        WikidataParser.ValidateFact(new KgStagedFact { FieldCode = fact.FieldCode, Language = fact.Language,
                            ValueJson = fact.ValueJson, ValueHash = WikidataParser.FactHash(fact.FieldCode, fact.Language, fact.ValueJson),
                            Status = fact.Quarantined ? "quarantined" : "pending", DiagnosticsJson = JsonSerializer.Serialize(fact.Diagnostics) });
                        if (EvidenceValue(fetched.Body, fact.Locator) == null) throw new InvalidDataException("evidence_locator_invalid");
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
            { fetched = fetched with { ErrorCode = "parser_invalid_schema", Retryable = false }; }
        }
        await SaveStep(id, token, item?.Id, fetched, manifest, parsed, ct); return true;
    }

    private async Task FailWithoutFetch(Guid id, string token, string error, CancellationToken ct)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(ct);
            var job = await db.IngestionJobs.SingleAsync(j => j.Id == id, ct);
            if (job.LeaseToken == token && job.CompletedAt == null) { job.LastErrorCode = error; await FinishJob(job, "failed", ct); await db.SaveChangesAsync(ct); }
            await tx.CommitAsync(ct);
        });
    }
    private async Task CompleteIfOwned(Guid id, string token, CancellationToken ct)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(ct);
            var job = await db.IngestionJobs.SingleAsync(j => j.Id == id, ct);
            if (job.LeaseToken == token && job.CompletedAt == null) { await FinishJob(job, null, ct); await db.SaveChangesAsync(ct); }
            await tx.CommitAsync(ct);
        });
    }
    private async Task FinishJob(KgIngestionJob job, string? state, CancellationToken ct)
    {
        var items = await db.IngestionItems.Where(i => i.JobId == job.Id).ToListAsync(ct);
        job.Status = state ?? (items.Any(i => i.Status == "failed") ? "completed_with_errors" : "completed");
        job.CompletedAt = DateTime.UtcNow; job.UpdatedAt = job.CompletedAt.Value; job.NextAttemptAt = null;
        job.LeaseToken = null; job.LeaseExpiresAt = null; job.Revision = Guid.NewGuid().ToString("N");
        var run = await db.ImportRuns.SingleAsync(r => r.Id == job.ImportRunId, ct);
        run.Status = job.Status; run.CompletedAt = job.CompletedAt;
        run.RecordsImported = items.Count(i => i.Status is "completed" or "quarantined"); run.RecordsUnchanged = items.Count(i => i.Status == "unchanged");
    }
}
