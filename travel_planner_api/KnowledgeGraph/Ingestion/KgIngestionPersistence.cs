using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KgIngestionService
{
    private async Task SaveStep(Guid jobId, string token, Guid? itemId, WikidataFetch fetch, IReadOnlyList<string>? manifest,
        ParsedWikidataEntity? parsed, CancellationToken ct)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear(); await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var job = await db.IngestionJobs.SingleAsync(j => j.Id == jobId, ct);
            if (job.LeaseToken != token || job.CompletedAt != null) { await transaction.CommitAsync(ct); return; }
            try
            {
                if(!Enabled || !config.GetSection("Catalog:EditorUserIds").GetChildren().Any(c=>int.TryParse(c.Value,out var allowed) && allowed==job.RequestedBy))
                    throw new InvalidOperationException("Collector or initiating authority revoked.");
                await RequireCurrentPolicy(await db.Policies.SingleOrDefaultAsync(p=>p.Id==job.PolicyId,ct),job.SourceId,ct);
            }
            catch(InvalidOperationException)
            {
                job.LastErrorCode="policy_or_authority_revoked";await FinishJob(job,"failed",ct);await db.SaveChangesAsync(ct);await transaction.CommitAsync(ct);return;
            }
            var item = itemId.HasValue ? await db.IngestionItems.SingleAsync(i => i.Id == itemId, ct) : null;
            if (item == null) job.DiscoveryAttempts++; else item.Attempts++;
            KgDocumentVersion? version = null;
            if (fetch.Body != null)
            {
                var key = KgOntology.Hash(fetch.Url);
                var document = await db.Documents.SingleOrDefaultAsync(d => d.SourceId == job.SourceId && d.DocumentKey == key, ct);
                if (document == null) { document = new() { SourceId = job.SourceId, DocumentKey = key, CanonicalUrl = fetch.Url, CreatedAt = DateTime.UtcNow }; db.Documents.Add(document); }
                var hash = KgOntology.Hash(fetch.Body);
                version = await db.DocumentVersions.SingleOrDefaultAsync(v => v.DocumentId == document.Id && v.ContentHash == hash, ct);
                if (version == null)
                {
                    version = new() { DocumentId = document.Id, PolicyId = job.PolicyId, ImportRunId = job.ImportRunId, ContentHash = hash,
                        CaptureKind = item == null ? "wikidata_discovery" : "wikidata_json", ContentJson = fetch.Body,
                        FetchedAt = fetch.CompletedAt, RecordedAt = DateTime.UtcNow,
                        ReferenceUrl = item == null ? "https://www.wikidata.org/wiki/Q25281" : "https://www.wikidata.org/wiki/" + item.ExternalId };
                    db.DocumentVersions.Add(version);
                }
            }
            db.FetchAttempts.Add(new() { JobId = jobId, RequestKey = item?.ExternalId ?? "discovery", RequestUrl = fetch.Url,
                HttpStatus = fetch.HttpStatus, ErrorCode = fetch.ErrorCode, BytesReceived = fetch.BytesReceived,
                StartedAt = fetch.StartedAt, CompletedAt = fetch.CompletedAt, RetryAfter = fetch.RetryAfter, DocumentVersionId = version?.Id });
            job.UpdatedAt = DateTime.UtcNow; job.LeaseToken = null; job.LeaseExpiresAt = null; job.Revision = Guid.NewGuid().ToString("N");
            if (fetch.ErrorCode != null)
            {
                job.LastErrorCode = fetch.ErrorCode;
                var attempts = item?.Attempts ?? job.DiscoveryAttempts;
                if (fetch.Retryable && attempts < 3)
                {
                    job.Status = "retry_wait";
                    job.NextAttemptAt = fetch.RetryAfter > DateTime.UtcNow ? fetch.RetryAfter : DateTime.UtcNow.AddSeconds(10 * attempts);
                    if (item != null) item.ErrorCode = fetch.ErrorCode;
                }
                else if (item == null) await FinishJob(job, "failed", ct);
                else { item.Status = "failed"; item.ErrorCode = fetch.ErrorCode; item.CompletedAt = DateTime.UtcNow; job.Status = "queued"; job.NextAttemptAt = null; }
            }
            else
            {
                job.LastErrorCode = null; job.Status = "queued"; job.NextAttemptAt = null;
                if (item == null)
                {
                    job.ManifestJson = JsonSerializer.Serialize(manifest!); job.DiscoveryVersionId = version!.Id;
                    foreach (var (id, index) in manifest!.Select((id, index) => (id, index)))
                        db.IngestionItems.Add(new() { JobId = jobId, ExternalId = id, Sequence = index });
                    if (manifest!.Count == 0) await FinishJob(job, "completed", ct);
                }
                else
                {
                    var existing = await db.StagedEntities.SingleOrDefaultAsync(e => e.SourceId == job.SourceId && e.ExternalId == parsed!.Id &&
                        e.SourceRevision == parsed.Revision && e.ParserVersion == job.ParserVersion, ct);
                    if (existing != null)
                    {
                        item.CandidateId = existing.Id;
                        var repeated=parsed!;
                        var oldFacts=await db.StagedFacts.AsNoTracking().Where(f=>f.CandidateId==existing.Id).ToArrayAsync(ct);
                        bool same;
                        try
                        {
                            var oldKeys=oldFacts.Select(f=>f.FieldCode+"|"+f.Status+"|"+KgSemanticDiff.Canonical(f.FieldCode,f.Language,f.ValueJson)).ToHashSet();
                            same=oldKeys.SetEquals(repeated.Facts.Select(f=>f.FieldCode+"|"+(f.Quarantined?"quarantined":"pending")+"|"+KgSemanticDiff.Canonical(f.FieldCode,f.Language,f.ValueJson))) &&
                                existing.Status==(repeated.Quarantined?"quarantined":"pending");
                        }
                        catch(Exception ex)when(ex is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException){same=false;}
                        item.Status=same?"unchanged":"quarantined";
                        item.ErrorCode=same?null:"revision_content_conflict";
                    }
                    else
                    {
                        var candidate = await StageParsed(job.SourceId, version!, parsed!, job.ParserVersion, "structured_parser", ct);
                        item.CandidateId = candidate.Id; item.Status = parsed!.Quarantined ? "quarantined" : "completed";
                    }
                    item.CompletedAt = DateTime.UtcNow;
                    if(existing==null)item.ErrorCode = null;
                }
            }
            // Save checkpoint atomically with evidence/candidates. A subsequent worker pass finalizes the run.
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        });
    }

    private async Task<KgStagedEntity> StageParsed(Guid sourceId, KgDocumentVersion version, ParsedWikidataEntity parsed, string parser, string method, CancellationToken ct)
    {
        var extraction = new KgExtractionRun { DocumentVersionId = version.Id, ExternalId = parsed.Id, SourceRevision = parsed.Revision,
            ParserVersion = parser, Method = method, ExtractedAt = DateTime.UtcNow, DiagnosticsJson = JsonSerializer.Serialize(parsed.Diagnostics) };
        db.ExtractionRuns.Add(extraction);
        var candidate = new KgStagedEntity { SourceId = sourceId, DocumentVersionId = version.Id, ExtractionRunId = extraction.Id,
            ExternalId = parsed.Id, SourceRevision = parsed.Revision, ParserVersion = parser, Label = parsed.Label,
            Status = parsed.Quarantined ? "quarantined" : "pending", DiagnosticsJson = extraction.DiagnosticsJson, CreatedAt = DateTime.UtcNow };
        db.StagedEntities.Add(candidate);
        var evidenceCache = (await db.Evidence.Where(e => e.DocumentVersionId == version.Id).ToListAsync(ct)).ToDictionary(e => e.Locator);
        foreach (var fact in parsed.Facts)
        {
            if (EvidenceValue(version.ContentJson, fact.Locator) == null) throw new InvalidDataException("evidence_locator_invalid");
            if (!evidenceCache.TryGetValue(fact.Locator, out var evidence))
            {
                evidence = new() { DocumentVersionId = version.Id, Locator = fact.Locator, Basis = "structured_source", ContentHash = version.ContentHash };
                evidenceCache.Add(fact.Locator, evidence); db.Evidence.Add(evidence);
            }
            var staged = new KgStagedFact { CandidateId = candidate.Id, EvidenceId = evidence.Id, FieldCode = fact.FieldCode, Language = fact.Language,
                ValueJson = fact.ValueJson, ValueHash = WikidataParser.FactHash(fact.FieldCode, fact.Language, fact.ValueJson),
                Status = fact.Quarantined ? "quarantined" : "pending", DiagnosticsJson = JsonSerializer.Serialize(fact.Diagnostics) };
            WikidataParser.ValidateFact(staged); db.StagedFacts.Add(staged);
        }
        return candidate;
    }
}
