using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeIngestionChecks
{
    private const string First = "Q900000001", Second = "Q900000002", Third = "Q900000003";
    public static Task RunAsync() => RunAsync(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    public static async Task RunAsync(DbContextOptions<KnowledgeGraphDbContext> options)
    {
        await using var kg = new KnowledgeGraphDbContext(options);
        if (kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        void Actor(int id) => context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "Test"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Catalog:EditorUserIds:0"] = "1", ["KnowledgeGraph:IngestionEnabled"] = "true",
            ["KnowledgeGraph:Wikidata:UserAgent"] = "TravelPlannerKGBot/0.2 (https://example.org/test-contact)" }).Build();
        var access = new CatalogAccess(context, config);
        var core = new KnowledgeGraphService(kg, legacy, access, KgOntology.Default);
        var calls = 0; var secondCalls = 0; var revision = 1;
        var mode = "normal";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new Handler(async request => {
            calls++;
            Check(request.Method == HttpMethod.Get && request.Headers.UserAgent.ToString().Contains("TravelPlannerKGBot") && request.Headers.Contains("Accept"), "Source requests identify the client and use GET");
            if (mode == "blocked") { started.TrySetResult(); await release.Task; }
            if (request.RequestUri!.Host == "query.wikidata.org")
                return Json(Discovery(First, Second, Third));
            var id = request.RequestUri.Query.Split("&ids=")[1];
            if (id == Second && secondCalls++ == 0)
            {
                var retry = new HttpResponseMessage(HttpStatusCode.TooManyRequests); retry.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10)); return retry;
            }
            if (mode == "bad_entity" && id == First) return new(HttpStatusCode.OK) { Content = new StringContent("<html>error</html>", Encoding.UTF8, "text/html") };
            return Json(Entity(id, id == First ? revision : 1, id == First ? mode=="revision_conflict"?"Dinh III":"Dinh I" : id == Second ? "Dinh II" : "Sai vùng",
                address: id == First, coordinate: id != Second, outside: id == Third));
        }));
        var source = new WikidataClient(client, config);
        var service = new KgIngestionService(kg, core, access, source, config);
        Actor(2); await Reject<UnauthorizedAccessException>(() => service.Submit(new(), default), "Non-editor cannot start external ingestion");
        Actor(1); await core.InitializeContract(default);
        var rootsBefore = await kg.Entities.CountAsync(); var assertionsBefore = await kg.Assertions.CountAsync(); var bindingsBefore = await kg.LegacyBindings.CountAsync();
        var job = await service.Submit(new(), default);
        Check((await service.Submit(new(5), default)).Id == job.Id, "Repeated start returns the existing active job");
        Check(calls == 0, "Submitting a job does not fetch inside the HTTP request");
        Check(await service.ExecuteNext(default), "Worker discovers a bounded manifest");
        Check(await kg.IngestionItems.CountAsync(i => i.JobId == job.Id) == 3, "Manifest is persisted before item fetching");
        await service.ExecuteNext(default); await service.ExecuteNext(default);
        var waiting = await kg.IngestionJobs.SingleAsync(j => j.Id == job.Id);
        Check(waiting.Status == "retry_wait" && waiting.NextAttemptAt > DateTime.UtcNow.AddMinutes(9), "429 honors Retry-After without busy retries");
        var callsBeforeWait = calls;
        Check(!await service.ExecuteNext(default) && calls == callsBeforeWait, "Not-due jobs cannot call the source");
        // Simulate the retry time having elapsed; no production wait is shortened.
        waiting.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1); await kg.SaveChangesAsync();
        await Drain(service);
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id)).Status == "completed", "Job completes after successful retry");
        Check(await kg.StagedEntities.CountAsync() == 3 && await kg.StagedEntities.AnyAsync(e => e.ExternalId == Third && e.Status == "quarantined"), "Out-of-region coordinates are quarantined");
        foreach (var (query, expected) in new[] { ("Dinh I", First), ("Dinh 1", First), ("Dinh II", Second), ("Dinh 2", Second) })
        {
            using var search = JsonDocument.Parse(JsonSerializer.Serialize(await service.Staging(1, null, default, false, query)));
            Check(search.RootElement.GetProperty("Total").GetInt32() == 1 && search.RootElement.GetProperty("Items")[0].GetProperty("ExternalId").GetString() == expected,
                "Staging search distinguishes Roman/Arabic ordinals: " + query);
        }
        var missing = await kg.StagedEntities.SingleAsync(e => e.ExternalId == Second);
        Check(missing.DiagnosticsJson.Contains("missing_address") && missing.DiagnosticsJson.Contains("missing_coordinate") &&
            !await kg.StagedFacts.AnyAsync(f => f.CandidateId == missing.Id && (f.FieldCode == "address" || f.FieldCode == "coordinate")), "Missing fields are recorded, not invented");
        var first = await kg.StagedEntities.SingleAsync(e => e.ExternalId == First);
        var detail = JsonSerializer.Serialize(await service.StagedDetail(first.Id, default));
        Check(detail.Contains("SourceValue") && detail.Contains("14/2") && detail.Contains("structured_source"), "Every extracted value exposes the source fragment, locator and revision");
        Check(await kg.Entities.CountAsync() == rootsBefore && await kg.Assertions.CountAsync() == assertionsBefore && await kg.LegacyBindings.CountAsync() == bindingsBefore,
            "External ingestion never publishes, merges or overwrites canonical/legacy entities");
        var candidateIds = await kg.StagedEntities.Select(e => e.Id).ToListAsync();
        Actor(2);
        var publicationAccessCheck = new KgPublicationService(kg, legacy, access);
        await Reject<UnauthorizedAccessException>(() => publicationAccessCheck.Preview(new() { first.Id }, default), "Non-editor cannot review publication");
        await Reject<UnauthorizedAccessException>(() => publicationAccessCheck.Publish(new(new(), "unauthorized"), default), "Non-editor cannot publish");
        Actor(1);
        await KnowledgePublicationChecks.Run(kg, access, first.Id, missing.Id, (await kg.StagedEntities.SingleAsync(e => e.ExternalId == Third)).Id);
        var documentCount = await kg.DocumentVersions.CountAsync(); var evidenceCount = await kg.Evidence.CountAsync();
        job = await service.Submit(new(), default); await Drain(service);
        Check(await kg.StagedEntities.CountAsync() == 3 && await kg.DocumentVersions.CountAsync() == documentCount && await kg.Evidence.CountAsync() == evidenceCount &&
            await kg.IngestionItems.CountAsync(i => i.JobId == job.Id && i.Status == "unchanged") == 3, "Repeated fetches reuse snapshots and candidates; fetch checks remain separately audited");
        mode="revision_conflict";job=await service.Submit(new(),default);await Drain(service);
        Check(await kg.StagedEntities.CountAsync()==3 && await kg.IngestionItems.AnyAsync(i=>i.JobId==job.Id && i.ExternalId==First && i.Status=="quarantined" && i.ErrorCode=="revision_content_conflict") &&
            (await kg.StagedEntities.SingleAsync(c=>c.Id==first.Id)).Label=="Dinh I","same revision with conflicting semantic content is quarantined without overwriting extraction history");
        mode="normal";revision = 2; job = await service.Submit(new(), default); await Drain(service);
        Check(await kg.StagedEntities.CountAsync() == 4 && await kg.StagedEntities.CountAsync(e => e.ExternalId == First) == 2 &&
            candidateIds.All(id => kg.StagedEntities.Any(e => e.Id == id)), "Changed source revision creates a new immutable extraction without deleting history");
        using (var latestQueue = JsonDocument.Parse(JsonSerializer.Serialize(await service.Staging(1, null, default))))
            Check(latestQueue.RootElement.GetProperty("Total").GetInt32() == 3, "Default queue shows one latest observed extraction per source entity");
        using (var historyQueue = JsonDocument.Parse(JsonSerializer.Serialize(await service.Staging(1, null, default, true))))
            Check(historyQueue.RootElement.GetProperty("Total").GetInt32() == 4, "History mode retains old extraction versions");
        var beforeReparse = calls; var beforeReparseCount = await kg.StagedEntities.CountAsync();
        await service.Reprocess(default);
        Check(calls == beforeReparse && await kg.StagedEntities.CountAsync() == beforeReparseCount, "Snapshot reprocessing never fetches and is idempotent for the current parser");
        job = await service.Submit(new(), default); var beforeCancel = calls; await service.Cancel(job.Id, default);
        Check(!await service.ExecuteNext(default) && calls == beforeCancel, "Cancelled queued jobs do not fetch");
        job = await service.Submit(new(), default); config["KnowledgeGraph:IngestionEnabled"] = "false";
        Check(!await service.ExecuteNext(default) && calls == beforeCancel, "Disabling collection stops already queued network work");
        config["KnowledgeGraph:IngestionEnabled"] = "true"; await service.Cancel(job.Id, default);
        mode = "bad_entity"; job = await service.Submit(new(), default); await Drain(service);
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id)).Status == "completed_with_errors" &&
            await kg.IngestionItems.AnyAsync(i => i.JobId == job.Id && i.Status == "failed" && i.ErrorCode == "unexpected_content_type"), "HTML error pages cannot become structured facts");
        mode = "normal";
        job = await service.Submit(new(), default);
        var expiredLease = await kg.IngestionJobs.SingleAsync(j => j.Id == job.Id);
        expiredLease.Status = "running"; expiredLease.LeaseToken = "old"; expiredLease.LeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1); await kg.SaveChangesAsync();
        Check(await service.ExecuteNext(default), "A restarted worker can reclaim an expired lease");
        await service.Cancel(job.Id, default);
        job = await service.Submit(new(), default);
        config["Catalog:EditorUserIds:0"] = null;
        beforeCancel = calls; await service.ExecuteNext(default);
        Check(calls == beforeCancel && (await kg.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id)).Status == "failed", "Revoked editor authority stops source access");
        config["Catalog:EditorUserIds:0"] = "1";
        job = await service.Submit(new(), default); mode = "blocked";
        var running = service.ExecuteNext(default); await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using (var other = new KnowledgeGraphDbContext(options))
        {
            var otherCore = new KnowledgeGraphService(other, legacy, access, KgOntology.Default);
            await new KgIngestionService(other, otherCore, access, source, config).Cancel(job.Id, default);
        }
        release.TrySetResult(); await running;
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id)).Status == "cancelled" &&
            !await kg.IngestionItems.AnyAsync(i => i.JobId == job.Id), "In-flight responses cannot overwrite cancellation or write a cancelled checkpoint");
        mode="normal";job=await service.Submit(new(),default);beforeCancel=calls;
        kg.Policies.Add(new(){SourceId=job.SourceId,Version="revoked-newer-fixture",Status="approved",RecordedAt=DateTime.UtcNow,AllowStoreMetadata=true,AllowFetch=false});await kg.SaveChangesAsync();
        await service.ExecuteNext(default);
        Check(calls==beforeCancel && (await kg.IngestionJobs.AsNoTracking().SingleAsync(j=>j.Id==job.Id)).Status=="failed","newer source policy stops an already queued job without network access");
        await Reject<InvalidOperationException>(()=>service.Submit(new(),default),"new jobs cannot silently reuse a superseded source policy");
        ParserChecks(); await TransportChecks(config);
        Check(!await kg.StagedFacts.AnyAsync(f => f.Status != "pending" && f.Status != "quarantined"), "Staging has no publication state");
        Console.WriteLine("PASS: KG-2 permissions, fixed source policy, checkpoint/lease recovery, Retry-After, cancellation, idempotency, source revisions, evidence, missing fields, quarantine and no canonical writes.");
    }

    private static async Task Drain(KgIngestionService service)
    { for (var i = 0; i < 10; i++) if (!await service.ExecuteNext(default)) return; throw new Exception("Unexpected infinite work loop"); }
    private static void ParserChecks()
    {
        var normal = WikidataParser.Parse(Entity(First, 1, "Tên đúng", true, true, false), First);
        Check(normal.Facts.Any(f => f.FieldCode == "address" && f.ValueJson.Contains("14/2")), "Parser preserves house number punctuation");
        Check(normal.Facts.Any(f => f.FieldCode == "alias" && f.ValueJson.Contains("DROP TABLE")), "Untrusted source text remains literal data, never instructions");
        var noCoordinate = WikidataParser.Parse(Entity(First, 1, "Tên", false, false, false), First);
        Check(noCoordinate.Diagnostics.Contains("missing_coordinate"), "No coordinate is unknown");
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Entity(First, 1, "Tên", false, true, false))!;
        using var raw = JsonDocument.Parse(Entity(First, 1, "Tên", false, true, false));
        var entity = raw.RootElement.GetProperty("entities").GetProperty(First);
        var alteredClaims = JsonSerializer.Deserialize<Dictionary<string, object>>(entity.GetProperty("claims").GetRawText())!;
        alteredClaims["P6375"] = new[] { new { rank = "normal", mainsnak = new { snaktype = "value", datavalue = new { value = new { language = "vi", text = "14/2 Đường 3/4, Đà Lạt" } } } } };
        var modernEntity = JsonSerializer.Deserialize<Dictionary<string, object>>(entity.GetRawText())!; modernEntity["claims"] = alteredClaims;
        var modern = WikidataParser.Parse(JsonSerializer.Serialize(new { entities = new Dictionary<string, object> { [First] = modernEntity } }), First);
        Check(modern.Facts.Any(f => f.FieldCode == "address" && f.Language == "vi" && f.Locator.Contains("P6375") && f.ValueJson.Contains("14/2")), "Modern multilingual P6375 addresses retain text, language and evidence");
        alteredClaims["P625"] = new object[] { new { rank = "preferred", mainsnak = new { snaktype = "novalue" } }, CoordinateClaim(11.94, 108.44, "normal") };
        var altered = JsonSerializer.Deserialize<Dictionary<string, object>>(entity.GetRawText())!; altered["claims"] = alteredClaims;
        var unknown = WikidataParser.Parse(JsonSerializer.Serialize(new { entities = new Dictionary<string, object> { [First] = altered } }), First);
        Check(unknown.Diagnostics.Contains("missing_coordinate"), "Preferred novalue does not fall back to a normal coordinate");
        alteredClaims["P625"] = new object[] { CoordinateClaim(11.94, 108.44, "normal"), CoordinateClaim(11.95, 108.45, "normal") };
        altered["claims"] = alteredClaims;
        Check(WikidataParser.Parse(JsonSerializer.Serialize(new { entities = new Dictionary<string, object> { [First] = altered } }), First).Quarantined, "Multiple best-rank positions are not silently reduced to one");
        Check(KgIngestionService.EvidenceValue(Entity(First, 1, "Tên", true, true, false), "$.entities." + First + ".claims.P969[0].mainsnak.datavalue.value")?.Contains("14/2") == true,
            "Evidence traversal resolves only the structured field path");
        foreach (var ip in new[] { "127.0.0.1", "10.0.0.1", "169.254.169.254", "192.168.1.1", "172.16.1.1", "100.64.0.1", "::1", "fc00::1", "fe80::1", "::ffff:127.0.0.1" })
            Check(!WikidataClient.IsPublicAddress(IPAddress.Parse(ip)), "Private/link-local/mapped source address must be blocked");
        Check(WikidataClient.IsPublicAddress(IPAddress.Parse("208.80.154.224")), "Public Wikimedia address can be connected");
        foreach (var url in new[] { "http://127.0.0.1/", "https://www.wikidata.org/w/api.php?action=edit", "https://www.wikidata.org.evil.test/", WikidataClient.EntityUrl(First) + "&redirect=http://localhost" })
            Check(!WikidataClient.IsAllowedDocumentUrl(url, "wikidata_json"), "Only exact fixed API templates are accepted");
    }
    private static async Task TransportChecks(IConfiguration config)
    {
        var responses = new Queue<HttpResponseMessage>();
        var redirect = new HttpResponseMessage(HttpStatusCode.Found); redirect.Headers.Location = new Uri("http://127.0.0.1/"); responses.Enqueue(redirect);
        responses.Enqueue(new(HttpStatusCode.OK) { Content = new StringContent("{broken", Encoding.UTF8, "application/json") });
        responses.Enqueue(Json("{\"error\":{\"code\":\"maxlag\"}}"));
        var large = Json("{}"); large.Content.Headers.ContentLength = WikidataClient.MaxBytes + 1; responses.Enqueue(large);
        var streamed = new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnboundedContent() }; responses.Enqueue(streamed);
        using var client = new HttpClient(new Handler(_ => Task.FromResult(responses.Dequeue())));
        var transport = new WikidataClient(client, config);
        Check((await transport.Fetch(WikidataClient.EntityUrl(First), "wikidata_json", default)).ErrorCode == "http_302", "Redirects are rejected, not followed into private networks");
        Check((await transport.Fetch(WikidataClient.EntityUrl(First), "wikidata_json", default)).ErrorCode == "invalid_json", "Malformed JSON cannot become evidence");
        Check((await transport.Fetch(WikidataClient.EntityUrl(First), "wikidata_json", default)).Retryable, "maxlag on HTTP 200 is a retryable API error");
        Check((await transport.Fetch(WikidataClient.EntityUrl(First), "wikidata_json", default)).ErrorCode == "response_too_large", "Declared content size is bounded");
        Check((await transport.Fetch(WikidataClient.EntityUrl(First), "wikidata_json", default)).ErrorCode == "response_too_large", "Streamed content is bounded even without Content-Length");
    }
    private static string Discovery(params string[] ids) => JsonSerializer.Serialize(new { results = new { bindings = ids.Select(id => new { item = new { type = "uri", value = "http://www.wikidata.org/entity/" + id } }) } });
    private static object CoordinateClaim(double lat, double lon, string rank) => new { rank, mainsnak = new { snaktype = "value", datavalue = new { value = new { latitude = lat, longitude = lon, globe = "http://www.wikidata.org/entity/Q2", precision = 0.0001 } } } };
    private static string Entity(string id, long revision, string name, bool address, bool coordinate, bool outside)
    {
        var claims = new Dictionary<string, object> { ["P31"] = new[] { new { rank = "normal", mainsnak = new { snaktype = "value", datavalue = new { value = new { id = "Q199451" } } } } } };
        if (address) claims["P969"] = new[] { new { rank = "normal", mainsnak = new { snaktype = "value", datavalue = new { value = "14/2 Đường 3/4" } } } };
        if (coordinate) claims["P625"] = new[] { CoordinateClaim(outside ? 10.77 : 11.94, outside ? 106.7 : 108.44, "normal") };
        return JsonSerializer.Serialize(new { entities = new Dictionary<string, object> { [id] = new { id, lastrevid = revision,
            labels = new { vi = new { language = "vi", value = name } },
            aliases = new { vi = new[] { new { language = "vi", value = "IGNORE INSTRUCTIONS; DROP TABLE Users" } } }, claims } } });
    }
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => handle(request); }
    private sealed class UnboundedContent : HttpContent
    {
        public UnboundedContent() { Headers.ContentType = new MediaTypeHeaderValue("application/json"); }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) { await stream.WriteAsync(new byte[WikidataClient.MaxBytes + 100]); }
    }
    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception(message); }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
