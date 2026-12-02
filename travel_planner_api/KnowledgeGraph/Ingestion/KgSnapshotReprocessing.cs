using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KgIngestionService
{
    public async Task<object> Reprocess(CancellationToken ct)
    {
        access.RequireEditor();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (db.Database.IsSqlServer()) await db.Database.ExecuteSqlRawAsync(
                "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WikidataSubmit',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'KG collection is busy.',1;", ct);
            var source = await db.Sources.SingleOrDefaultAsync(s => s.SourceKey == WikidataClient.SourceKey, ct) ?? throw new InvalidOperationException("Chưa có snapshot Wikidata để xử lý lại.");
            if (await db.IngestionJobs.AnyAsync(j => j.SourceId == source.Id && j.CompletedAt == null, ct)) throw new InvalidOperationException("Chờ đợt thu thập hiện tại hoàn tất trước khi trích xuất lại.");
            var candidates = await db.StagedEntities.AsNoTracking().Where(e => e.SourceId == source.Id).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);
            var latest = candidates.DistinctBy(e => e.ExternalId).OrderBy(e => e.ExternalId).ToList();
            if (latest.Count is < 1 or > 30) throw new InvalidOperationException("Xử lý lại snapshot chỉ hỗ trợ bộ thử nghiệm từ 1 đến 30 địa điểm.");
            var firstVersion = await db.DocumentVersions.SingleAsync(v => v.Id == latest[0].DocumentVersionId, ct);
            var policy = await db.Policies.SingleAsync(p => p.Id == firstVersion.PolicyId, ct); RequirePolicy(policy, source.Id);
            var now = DateTime.UtcNow;
            var run = new KgImportRun { Kind = "wikidata_reparse", ContractVersion = KgOntology.Default.Version, ActorKey = $"user:{access.UserId}", StartedAt = now };
            db.ImportRuns.Add(run);
            var job = new KgIngestionJob { SourceId = source.Id, PolicyId = policy.Id, ImportRunId = run.Id, RequestedBy = access.UserId,
                ScopeCode = WikidataClient.Scope + ":reparse", Limit = latest.Count, CreatedAt = now, UpdatedAt = now,
                ManifestJson = JsonSerializer.Serialize(latest.Select(e => e.ExternalId)) };
            db.IngestionJobs.Add(job);
            var imported = 0; var unchanged = 0;
            foreach (var (previous, index) in latest.Select((value, index) => (value, index)))
            {
                var existing = candidates.SingleOrDefault(e => e.ExternalId == previous.ExternalId && e.SourceRevision == previous.SourceRevision && e.ParserVersion == WikidataParser.Version);
                var result = existing;
                if (result == null)
                {
                    var version = await db.DocumentVersions.SingleAsync(v => v.Id == previous.DocumentVersionId, ct);
                    RequirePolicy(await db.Policies.SingleAsync(p => p.Id == version.PolicyId, ct), source.Id);
                    if (version.CaptureKind != "wikidata_json" || version.ContentJson == null || version.FetchedAt == null || version.RetentionDeadline<=DateTime.UtcNow) throw new InvalidOperationException("Không có snapshot còn hạn tải thực tế để xử lý lại.");
                    var parsed = WikidataParser.Parse(version.ContentJson, previous.ExternalId);
                    if (parsed.Revision != previous.SourceRevision) throw new InvalidDataException("Snapshot revision mismatch.");
                    result = await StageParsed(source.Id, version, parsed, WikidataParser.Version, "snapshot_reparse", ct); imported++;
                }
                else unchanged++;
                db.IngestionItems.Add(new() { JobId = job.Id, ExternalId = result.ExternalId, Sequence = index, CandidateId = result.Id,
                    Status = existing != null ? "unchanged" : result.Status == "quarantined" ? "quarantined" : "completed", CompletedAt = DateTime.UtcNow });
            }
            job.Status = "completed"; job.CompletedAt = DateTime.UtcNow; job.UpdatedAt = job.CompletedAt.Value;
            run.Status = "completed"; run.CompletedAt = job.CompletedAt; run.RecordsImported = imported; run.RecordsUnchanged = unchanged;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return (object)new { JobId = job.Id, Reprocessed = imported, Unchanged = unchanged, NetworkRequests = 0, ParserVersion = WikidataParser.Version };
        });
    }
}
