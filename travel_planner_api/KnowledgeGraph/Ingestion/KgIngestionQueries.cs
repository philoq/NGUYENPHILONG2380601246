using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KgIngestionService
{
    public async Task<object> Jobs(CancellationToken ct)
    {
        access.RequireEditor();
        var jobs = await db.IngestionJobs.AsNoTracking().OrderByDescending(j => j.CreatedAt).Take(10).ToListAsync(ct);
        var ids = jobs.Select(j => j.Id).ToArray();
        var items = await db.IngestionItems.AsNoTracking().Where(i => ids.Contains(i.JobId)).ToListAsync(ct);
        return jobs.Select(j => new { Job = j, Mode = j.ScopeCode.EndsWith(":reparse", StringComparison.Ordinal) ? "snapshot_reparse" : "collection", Total = items.Count(i => i.JobId == j.Id),
            Processed = items.Count(i => i.JobId == j.Id && i.Status != "pending"), Failed = items.Count(i => i.JobId == j.Id && i.Status == "failed"),
            Quarantined = items.Count(i => i.JobId == j.Id && i.Status == "quarantined"), Unchanged = items.Count(i => i.JobId == j.Id && i.Status == "unchanged") });
    }
    public async Task<object> JobDetail(Guid id, CancellationToken ct)
    {
        access.RequireEditor();
        var job = await db.IngestionJobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy đợt thu thập.");
        return new { Job = job, Items = await db.IngestionItems.AsNoTracking().Where(i => i.JobId == id).OrderBy(i => i.Sequence).ToListAsync(ct),
            Attempts = await db.FetchAttempts.AsNoTracking().Where(a => a.JobId == id).OrderByDescending(a => a.StartedAt).Take(100).ToListAsync(ct) };
    }
    public async Task<object> Cancel(Guid id, CancellationToken ct)
    {
        access.RequireEditor();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(ct);
            var job = await db.IngestionJobs.SingleOrDefaultAsync(j => j.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy đợt thu thập.");
            if (!Finished(job.Status))
            {
                job.LastErrorCode = "cancelled_by_editor"; await FinishJob(job, "cancelled", ct); await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct); return (object)new { job.Id, job.Status, job.CompletedAt };
        });
    }
    public async Task<object> Staging(int page, string? status, CancellationToken ct, bool includeHistory = false, string? query = null)
    {
        access.RequireEditor();
        if (page is < 1 or > 10000 || status is not (null or "pending" or "quarantined") || query?.Length > 200) throw new ArgumentException("Trang, trạng thái hoặc từ khóa không hợp lệ.");
        var entries = db.StagedEntities.AsNoTracking().AsQueryable();
        if (!includeHistory) entries = entries.Where(e => !db.StagedEntities.Any(n => n.SourceId == e.SourceId && n.ExternalId == e.ExternalId && n.CreatedAt > e.CreatedAt));
        if (status != null) entries = entries.Where(e => e.Status == status);
        int total; List<KgStagedEntity> found;
        if (string.IsNullOrWhiteSpace(query))
        {
            total = await entries.CountAsync(ct);
            found = await entries.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id).Skip((page - 1) * 30).Take(30).ToListAsync(ct);
        }
        else
        {
            // The KG-2 pilot is bounded. A dedicated indexed search projection is needed beyond this scope.
            var candidates = await entries.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id).Take(1001).ToListAsync(ct);
            if (candidates.Count > 1000) throw new InvalidOperationException("Tập tìm kiếm vượt phạm vi KG-2; cần thu hẹp bộ lọc hoặc bổ sung chỉ mục tìm kiếm.");
            var ids = candidates.Select(e => e.Id).ToArray();
            var labels = await db.StagedFacts.AsNoTracking().Where(f => ids.Contains(f.CandidateId) && (f.FieldCode == "name" || f.FieldCode == "alias"))
                .Select(f => new { f.CandidateId, f.ValueJson }).ToListAsync(ct);
            static string Text(string value) { using var json = JsonDocument.Parse(value); return json.RootElement.GetProperty("text").GetString() ?? ""; }
            var labelLookup = labels.ToLookup(f => f.CandidateId, f => Text(f.ValueJson));
            var matches = candidates.Select(e => new { Entry = e, Rank = PlaceNameSearch.Rank(query, e.Label, labelLookup[e.Id]) })
                .Where(e => e.Rank.HasValue).OrderBy(e => e.Rank).ThenByDescending(e => e.Entry.CreatedAt).ThenBy(e => e.Entry.Id).Select(e => e.Entry).ToList();
            total = matches.Count; found = matches.Skip((page - 1) * 30).Take(30).ToList();
        }
        return new { Page = page, PageSize = 30, Total = total, IncludesHistory = includeHistory, Query = query, Items = found };
    }
    public async Task<object> StagedDetail(Guid id, CancellationToken ct)
    {
        access.RequireEditor();
        var candidate = await db.StagedEntities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy dữ liệu chờ đối chiếu.");
        var version = await db.DocumentVersions.AsNoTracking().SingleAsync(v => v.Id == candidate.DocumentVersionId, ct);
        if(version.RetentionDeadline<=DateTime.UtcNow || version.ContentJson==null)throw new InvalidOperationException("Nội dung nguồn đã hết hạn hoặc đã được xử lý; chỉ còn metadata truy vết trong mục retention.");
        var document = await db.Documents.AsNoTracking().SingleAsync(d => d.Id == version.DocumentId, ct);
        var extraction = await db.ExtractionRuns.AsNoTracking().SingleAsync(e => e.Id == candidate.ExtractionRunId, ct);
        var facts = await (from fact in db.StagedFacts.AsNoTracking()
            join evidence in db.Evidence.AsNoTracking() on fact.EvidenceId equals evidence.Id
            where fact.CandidateId == id select new { Fact = fact, Evidence = evidence }).ToListAsync(ct);
        static string? FactText(string json) { using var value = JsonDocument.Parse(json); return value.RootElement.GetProperty("text").GetString(); }
        var names = facts.Where(f => f.Fact.FieldCode is "name" or "alias").Select(f => FactText(f.Fact.ValueJson))
            .Select(LocationCatalogService.Key).Where(s => s.Length > 1).Distinct().ToArray();
        var matches = await (from a in db.Assertions.AsNoTracking() join n in db.Names.AsNoTracking() on a.ObjectId equals n.EntityId
            where a.PredicateCode == "NAMED_AS" && a.RecordedTo == null && names.Contains(n.NormalizedText)
            select new { EntityId = a.SubjectId, Name = n.Text }).Distinct().Take(8).ToListAsync(ct);
        return new { Candidate = candidate, Extraction = extraction,
            Source = new { document.CanonicalUrl, version.ReferenceUrl, version.ContentHash, version.FetchedAt, version.CaptureKind,
                License = "CC0 structured data", LicenseUrl = "https://www.wikidata.org/wiki/Wikidata:Licensing" },
            Facts = facts.Select(f => new { f.Fact, f.Evidence.Locator, f.Evidence.Basis,
                SourceValue = EvidenceValue(version.ContentJson, f.Evidence.Locator) }),
            PotentialMatches = matches.Select(m => new { m.EntityId, m.Name, Reason = "same_normalized_name_only" }),
            Warning = "Dữ liệu Wikidata đang chờ đối chiếu. Tên giống chỉ là gợi ý kiểm tra; chưa gộp danh tính, chưa công bố và chưa dùng để lập lịch." };
    }
    public static string? EvidenceValue(string? content, string locator)
    {
        if (content == null || !locator.StartsWith("$.", StringComparison.Ordinal)) return null;
        try
        {
            using var document = JsonDocument.Parse(content); var value = document.RootElement;
            foreach (var segment in locator[2..].Split('.'))
            {
                var match = Regex.Match(segment, @"\A([A-Za-z0-9_]+)(?:\[([0-9]{1,3})\])?\z");
                if (!match.Success || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(match.Groups[1].Value, out value)) return null;
                if (match.Groups[2].Success)
                {
                    var index = int.Parse(match.Groups[2].Value);
                    if (value.ValueKind != JsonValueKind.Array || index >= value.GetArrayLength()) return null;
                    value = value[index];
                }
            }
            var result = value.GetRawText(); return result.Length <= 4096 ? result : null;
        }
        catch (JsonException) { return null; }
    }
}
