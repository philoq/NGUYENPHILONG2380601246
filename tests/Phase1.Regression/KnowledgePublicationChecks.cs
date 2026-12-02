using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
using Microsoft.Extensions.Logging.Abstractions;

internal static class KnowledgePublicationChecks
{
    public static async Task Run(KnowledgeGraphDbContext kg, CatalogAccess access, Guid valid, Guid missing, Guid quarantined)
    {
        var builder = new DbContextOptionsBuilder<TravelPlannerDbContext>();
        if (kg.Database.IsSqlServer()) builder.UseSqlServer(kg.Database.GetConnectionString());
        else builder.UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        await using var db = new TravelPlannerDbContext(builder.Options);
        if (db.Database.IsSqlServer())
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(db.Database.GetDbConnection().Database, "^TravelPlannerKgTest_[a-f0-9]{32}$"))
                throw new InvalidOperationException("Publication SQL checks require an isolated disposable test database.");
            foreach (var sql in System.Text.RegularExpressions.Regex.Split(db.Database.GenerateCreateScript(), @"^GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
                if (!string.IsNullOrWhiteSpace(sql)) await db.Database.ExecuteSqlRawAsync(sql);
            // KG-1 checks already created bridge identities 1/2 in this disposable DB.
            await db.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('LocationCatalogEntries', RESEED, 1000); DBCC CHECKIDENT ('Locations', RESEED, 2000);");
        }
        var graph = new KnowledgeGraphService(kg, db, access, KgOntology.Default);
        var synchronizer = new KgCatalogSynchronizer(graph, access, NullLogger<KgCatalogSynchronizer>.Instance);
        var service = new KgPublicationService(kg, db, access, synchronizer);
        var catalog = new LocationCatalogService(db, access, synchronizer);
        var beforeFacts = await kg.StagedFacts.CountAsync();
        await CheckLinking(kg, access, valid, db.Database.IsSqlServer() ? builder.Options : null);
        Check(!KgPublicationService.NamesEqual("Dinh I", new[] { "Dinh II" }, "Dinh II", new[] { "Dinh I" }), "Conflicting ordinals cannot merge via aliases");
        Check(KgPublicationService.NamesEqual("Dinh I", Array.Empty<string>(), "Dinh 1 Đà Lạt", Array.Empty<string>()), "Roman/numeric identity match");
        var preview = (await service.Preview(new() { valid }, default)).Single();
        Check(preview.Blockers.Length == 0 && preview.Matches.Count == 0, "Valid sourced place can be reviewed");
        Check((await service.Preview(new() { missing, quarantined }, default)).All(p => p.Blockers.Length > 0), "Missing coordinate and quarantine block publication");
        await Reject<DbUpdateConcurrencyException>(() => service.Publish(new(new() { new(valid, "stale", "attraction") }, "review"), default), "Stale preview rejected");
        await Reject<ArgumentException>(() => service.Publish(new(new() { new(valid, preview.Token, "invented") }, "review"), default), "Invalid classification rejected");
        if (db.Database.IsSqlServer())
        {
            var bad = (await service.Preview(new() { missing }, default)).Single();
            await Reject<InvalidOperationException>(() => service.Publish(new(new() { new(valid, preview.Token, "attraction"), new(missing, bad.Token, "attraction") }, "rollback test"), default), "Atomic batch failure");
            Check(await db.LocationCatalogEntries.CountAsync() == 0 && await db.LocationCatalogAudits.CountAsync() == 0, "SQL rolls back all writes in a failed batch");
        }
        var published = JsonSerializer.Serialize(await service.Publish(new(new() { new(valid, preview.Token, "attraction") }, "Checked source name and coordinate; test only"), default));
        Check(published.Contains("\"Succeeded\":true"), "Publication reports successful automatic projection");
        var entry = await db.LocationCatalogEntries.AsNoTracking().SingleAsync();
        Check(entry.Status == "approved" && entry.CoordinateStatus == "unverified", "Publishes for search without claiming verified entrance");
        Check((await catalog.Search("Dinh 1", "Đà Lạt", 10, default)).Count == 1 && (await catalog.Search("Dinh II", null, 10, default)).Count == 0, "Published place searchable with correct ordinal");
        Check(JsonSerializer.Serialize(await graph.Search("Dinh 1", 10, default)).Contains("Dinh I"), "Published place is immediately searchable in KG without manual import");
        await service.Publish(new(new() { new(valid, preview.Token, "attraction") }, "Retry"), default);
        Check(await db.LocationCatalogEntries.CountAsync() == 1 && await db.LocationCatalogAudits.CountAsync(a => a.Action == "kg_publish_v1") == 1, "Repeated publication is idempotent");
        var audit = await db.LocationCatalogAudits.SingleAsync(a => a.Action == "kg_publish_v1");
        using var proof = JsonDocument.Parse(audit.After!);
        Check(proof.RootElement.GetProperty("EvidenceIds").GetArrayLength() > 0 && proof.RootElement.GetProperty("CandidateId").GetGuid() == valid, "Audit preserves snapshot/fact/evidence provenance");
        Check(await kg.StagedFacts.CountAsync() == beforeFacts && (await kg.StagedEntities.AsNoTracking().SingleAsync(e => e.Id == valid)).Status == "pending", "Publication does not mutate source history");
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        using var http = new HttpClient();
        var ai = new AiItineraryService(db, new GeminiService(http, config));
        var plan = await ai.GenerateItineraryAsync(new() { Destination = "Đà Lạt", NumberOfDays = 3, NumberOfPeople = 2, Preferences = "Dinh 1" });
        var visit = plan!.Days.SelectMany(d => d.Destinations).Single(d => d.PlaceId == "catalog:" + entry.Id);
        Check(visit.LocationName == "Dinh I" && visit.Latitude.HasValue && visit.CostEstimation == null && visit.AccessStatus == "unverified", "Planner uses approved catalog identity and retains unknown costs/access");
        await catalog.Review(entry.Id, new(entry.Revision, "archive", "Retract test publication"), default);
        Check((await catalog.Search("Dinh 1", null, 10, default)).Count == 0, "Retraction removes public search result");
        var retracted = await ai.GenerateItineraryAsync(new() { Destination = "Đà Lạt", NumberOfDays = 3, Preferences = "Dinh 1" });
        Check(!retracted!.Days.SelectMany(d => d.Destinations).Any(d => d.PlaceId == "catalog:" + entry.Id), "Retracted place is excluded from new plans");
        Check(JsonSerializer.Serialize(await graph.Search("Dinh 1", 10, default)).Contains("Dinh I"), "Retraction preserves KG identity and history");
        var bindingsBefore = await kg.LegacyBindings.CountAsync();
        Check((await synchronizer.Sync(default)).Succeeded && await kg.LegacyBindings.CountAsync() == bindingsBefore, "Explicit sync retry is idempotent");
        await CheckSyncFailureRecovery(kg, db, access, graph, synchronizer, entry.Id);
        var lakeContext = new KgLakeContextService(kg, access);
        var lakeInput = new KgLakeContext(entry.Id, "Dinh I", "viewpoint", 11.94, 108.44, "https://example.org/point",
            "Test access candidate", 11.9401, 108.4401, "unknown", new[] { "https://example.org/access" }, "Test-only control observation; no car entrance verification");
        await lakeContext.Record(lakeInput, default);
        var apCount = await kg.AccessPoints.CountAsync();
        await lakeContext.Record(lakeInput, default);
        Check(await kg.AccessPoints.CountAsync() == apCount, "Manual point-role review is idempotent");
        Check(await kg.AccessPoints.AnyAsync(p => p.Status == "unknown" && p.Mode == "unknown"), "Candidate access point cannot claim documented car access");
        var rootId = (await kg.LegacyBindings.SingleAsync(b => b.LegacyTable == "LocationCatalogEntries" && b.LegacyId == entry.Id)).EntityId;
        var extended = JsonSerializer.Serialize(await graph.Detail(rootId, default));
        Check(extended.Contains("Test access candidate") && extended.Contains("ReviewNoteJson") && extended.Contains("AccessPoints"), "KG detail includes access names, positions and review evidence");
        Check((await db.LocationCatalogEntries.AsNoTracking().SingleAsync(e => e.Id == entry.Id)).AccessLatitude == null, "Review candidates never overwrite catalog access coordinates");
        Console.WriteLine("PASS: KG-3 preview, ordinal matching, gates, publication, provenance, retry, search, planning and retraction" + (db.Database.IsSqlServer() ? " (SQL including atomic rollback)" : ""));
    }
    private static async Task CheckLinking(KnowledgeGraphDbContext kg, CatalogAccess access, Guid valid, DbContextOptions<TravelPlannerDbContext>? sqlOptions = null)
    {
        foreach (var name in new[] { "Dinh 1", "Dinh II", "Dinh I Đà Lạt" })
        {
            await using var db = new TravelPlannerDbContext(sqlOptions ?? new DbContextOptionsBuilder<TravelPlannerDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
            var catalog = new LocationCatalogService(db, access);
            var service = new KgPublicationService(kg, db, access);
            await catalog.Import(new(new() { new CatalogDraft { Name = name, City = "Đà Lạt", SourceUrl = "https://example.org/palace",
                SourceReviewedOn = DateOnly.FromDateTime(DateTime.UtcNow), Latitude = 11.94, Longitude = 108.44 } }, true), default);
            var entry = await db.LocationCatalogEntries.SingleAsync();
            try
            {
            var pending = (await service.Preview(new() { valid }, default)).Single();
            Check(pending.Matches.Count == 1 && pending.Matches[0].RequiresApproval, "Pending target requires explicit approval choice");
            if (name == "Dinh 1")
            {
                Check(pending.Matches[0].CanLink && pending.Matches[0].Reasons.Length == 0, "Valid pending target supports combined approval/link");
                await Reject<ArgumentException>(() => service.Publish(new(new() { new(valid, pending.Token, "attraction", entry.Id) }, "test"), default), "Pending target cannot be approved without explicit consent");
                await service.Publish(new(new() { new(valid, pending.Token, "attraction", entry.Id, true) }, "Combined review test"), default);
                Check(await db.LocationCatalogEntries.CountAsync() == 1 && (await db.LocationCatalogEntries.SingleAsync()).Status == "approved" &&
                    await db.LocationCatalogAudits.CountAsync(a => a.Action == "kg_approve_target_v1") == 1, "Combined approval/link preserves identity and records both actions");
                await service.Publish(new(new() { new(valid, pending.Token, "attraction", entry.Id, true) }, "Retry"), default);
                Check(await db.LocationCatalogAudits.CountAsync(a => a.Action == "kg_approve_target_v1") == 1, "Combined approval retry does not duplicate approval");
                continue;
            }
            await catalog.Review(entry.Id, new(entry.Revision, "approve", "Test"), default);
            var p = (await service.Preview(new() { valid }, default)).Single();
            await Reject<InvalidOperationException>(() => service.Publish(new(new() { new(valid, p.Token, "attraction") }, "test"), default), "Near/exact matches prevent duplicate create");
            if (name == "Dinh II")
            {
                Check(!p.Matches[0].CanLink, "Wrong ordinal blocked despite same coordinates");
                Check(p.Matches[0].Reasons.Any(r => r.Contains("số thứ tự")), "Wrong ordinal has an actionable reason");
                await Reject<ArgumentException>(() => service.Publish(new(new() { new(valid, p.Token, "attraction", entry.Id) }, "test"), default), "Wrong target cannot be forced by ID");
            }
            else
            {
                Check(p.Matches[0].CanLink, "Reviewed matching name and coordinate can link");
                await Reject<DbUpdateConcurrencyException>(() => service.Publish(new(new() { new(valid, pending.Token, "attraction", entry.Id) }, "test"), default), "Target state changes invalidate preview");
                await service.Publish(new(new() { new(valid, p.Token, "attraction", entry.Id) }, "test"), default);
                Check(await db.LocationCatalogEntries.CountAsync() == 1 && (await db.Locations.SingleAsync()).Name == name &&
                    (await db.LocationCatalogEntries.SingleAsync()).SourceUrl == "https://example.org/palace", "Evidence link preserves existing reviewed fields and identity");
            }
            }
            finally
            {
                if (db.Database.IsSqlServer())
                {
                    db.ChangeTracker.Clear();
                    db.LocationCatalogAudits.RemoveRange(await db.LocationCatalogAudits.Where(a => a.EntryId == entry.Id).ToListAsync());
                    db.LocationCatalogAliases.RemoveRange(await db.LocationCatalogAliases.Where(a => a.EntryId == entry.Id).ToListAsync());
                    db.LocationCatalogEntries.Remove(await db.LocationCatalogEntries.SingleAsync(e => e.Id == entry.Id));
                    await db.SaveChangesAsync();
                    db.Locations.Remove(await db.Locations.SingleAsync(e => e.LocationId == entry.LocationId));
                    await db.SaveChangesAsync();
                }
            }
        }
    }
    private sealed class UnavailableProjection : IKgCatalogSynchronizer
    {
        public Task<KgCatalogSyncResult> Sync(CancellationToken ct) => Task.FromResult(new KgCatalogSyncResult(false, "Projection unavailable in test"));
    }
    private static async Task CheckSyncFailureRecovery(KnowledgeGraphDbContext kg, TravelPlannerDbContext db, CatalogAccess access,
        KnowledgeGraphService graph, KgCatalogSynchronizer synchronizer, int entryId)
    {
        db.ChangeTracker.Clear();
        var entry = await db.LocationCatalogEntries.SingleAsync(e => e.Id == entryId);
        var failingCatalog = new LocationCatalogService(db, access, new UnavailableProjection());
        var result = JsonSerializer.Serialize(await failingCatalog.Review(entry.Id, new(entry.Revision, "approve", "Projection failure test"), default));
        Check(result.Contains("\"Succeeded\":false") && (await db.LocationCatalogEntries.AsNoTracking().SingleAsync(e => e.Id == entryId)).Status == "approved",
            "Failed projection is reported without losing committed approval");
        Check((await synchronizer.Sync(default)).Succeeded && JsonSerializer.Serialize(await graph.Search("Dinh 1", 10, default)).Contains("Dinh I"),
            "Retry recovers projection from persisted catalog state");
    }
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { return; } throw new Exception(message); }
}
