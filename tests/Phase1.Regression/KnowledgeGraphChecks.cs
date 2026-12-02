using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeGraphChecks
{
    public static Task RunAsync() => Run(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    public static async Task RunSqlAsync()
    {
        // Only the generated, isolated test database is created/dropped. Never run tests in the real database.
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", optional: true).AddEnvironmentVariables().Build();
        var cs = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")) { InitialCatalog = "master", Pooling = false };
        var name = "TravelPlannerKgTest_" + Guid.NewGuid().ToString("N");
        await using var admin = new SqlConnection(cs.ConnectionString); await admin.OpenAsync();
        await using (var create = new SqlCommand($"CREATE DATABASE [{name}]", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            cs.InitialCatalog = name;
            var sqlOptions = new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(cs.ConnectionString,
                sql => sql.MigrationsHistoryTable("__KgMigrationsHistory")).Options;
            await Run(sqlOptions);
            await KnowledgeIngestionChecks.RunAsync(sqlOptions);
            await KnowledgeOperationalChecks.Run(sqlOptions);
            await KnowledgeCalendarChecks.RunAsync(sqlOptions);
            await KnowledgePricingContractChecks.Run(sqlOptions);
            await KnowledgePriceCalculationChecks.Run(sqlOptions);
            KnowledgeBudgetChecks.Run();
            await KnowledgePricingReviewChecks.Run(sqlOptions);
            await KnowledgePricingIntakeChecks.Run(sqlOptions);
            await KnowledgeRoutingChecks.Run(sqlOptions);
            await KnowledgePlannerChecks.Run(sqlOptions);
            await KnowledgeReferenceChecks.Run(sqlOptions);
        }
        finally
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^TravelPlannerKgTest_[a-f0-9]{32}$")) throw new Exception("Unsafe test DB name");
            await using var drop = new SqlCommand($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("PASS: KG SQL Server migration, constraints, idempotency, rollback and immutable history in isolated disposable database.");
    }

    private static async Task Run(DbContextOptions<KnowledgeGraphDbContext> kgOptions)
    {
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg = new KnowledgeGraphDbContext(kgOptions);
        if (kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        void Actor(int id) => context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "Test"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Catalog:EditorUserIds:0"] = "1" }).Build();
        var service = new KnowledgeGraphService(kg, db, new CatalogAccess(context, config), KgOntology.Default);
        db.Locations.AddRange(new Location { LocationId = 1, Name = "Café Cùng Tên", Address = "14/2 Đường 3/4" },
            new Location { LocationId = 2, Name = "Café Cùng Tên", Address = "142 Đường 3/4" },
            new Location { LocationId = 99, Name = "Personal stop", Address = "Private", Description = "Do not import" });
        db.LocationCatalogEntries.AddRange(new LocationCatalogEntry { Id = 1, LocationId = 1, Kind = "cafe", HouseNumber = "14/2", Street = "3/4", Status = "approved", IsActive = true,
            SourceUrl = "https://example.org/venue", SourceReviewedOn = new(2026, 10, 18), VerificationScope = "name_only", ApprovedBy = 1, ApprovedAt = new(2026, 10, 18),
            SuggestedMinutes = 60, Area = "Trung tâm", Aliases = new() { new() { Name = "Tên thay thế", NormalizedName = "tenthaythe" } } },
            new LocationCatalogEntry { Id = 2, LocationId = 2, Kind = "cafe", HouseNumber = "142", Status = "pending", SourceUrl = "https://example.org/other", VerificationScope = "name_address" });
        db.Properties.Add(new Property { PropertyId = 1, Name = "Café Cùng Tên", Address = "Listing address", PricePerNight = 100000,
            Latitude = 11.94m, Longitude = 108.44m, CheckInTime = "14:00", CheckOutTime = "12:00" });
        db.Itineraries.Add(new Itinerary { ItineraryId = 10, OwnerId = 1, Title = "Preserve trip" });
        db.ItineraryDays.Add(new ItineraryDay { DayId = 1, ItineraryId = 10, DayNumber = 1 });
        db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = 1, DayId = 1, LocationId = 1, VisitOrder = 1, Notes = "Keep original notes" });
        db.LocationCatalogAudits.Add(new() { Id = 1, EntryId = 1, ActorId = 1, Action = "approve", After = "{\"legacy\":true}" });
        db.LocationCatalogProposals.Add(new() { Id = 1, EntryId = 1, SubmittedBy = 2, Payload = "{\"name\":\"proposal\"}" });
        await db.SaveChangesAsync();
        Actor(2);
        await Reject<UnauthorizedAccessException>(() => service.InitializeContract(default), "Non-editor cannot register or import KG");
        Actor(1); await service.InitializeContract(default);
        Check(await kg.EntityTypes.CountAsync() == 54 && await kg.Predicates.CountAsync() == 69, "Versioned registry contains 54 node types, 66 relations and 3 scalar predicates");
        var preview = await service.Import(new(), default);
        Check(!preview.Committed && preview.Preview.NewEntities == 3 && preview.Preview.UncataloguedLocations == 1 && await kg.Entities.CountAsync() == 0, "Preview does not mutate data or import uncatalogued private locations");
        await service.Import(new(true, preview.Preview.PreviewHash), default);
        var bindings = await kg.LegacyBindings.AsNoTracking().ToListAsync();
        var root = bindings.Single(b => b.LegacyTable == "LocationCatalogEntries" && b.LegacyId == 1).EntityId;
        Check(bindings.Count == 5 && bindings.Select(b => b.EntityId).Distinct().Count() == 3 && bindings.Single(b => b.LegacyTable == "Locations" && b.LegacyId == 1).EntityId == root,
            "Same names and hotel listing remain distinct; only explicit catalog FK shares identity");
        Check(await kg.Addresses.AnyAsync(a => a.HouseNumber == "14/2") && await kg.Addresses.AnyAsync(a => a.HouseNumber == "142"), "Slash house numbers remain distinct strings");
        Check(await kg.Assertions.AnyAsync(a => a.SubjectId == root && a.PredicateCode == "NAMED_AS" && a.ReviewState == "validated") &&
            !await kg.Assertions.AnyAsync(a => a.SubjectId == root && a.PredicateCode == "HAS_ADDRESS" && a.ReviewState == "validated"), "Name-only legacy approval does not approve address");
        Check(!await kg.Assertions.AnyAsync(a => a.ValidFrom != null || a.EvidenceStatus != "insufficient" || a.ReviewState == "published") &&
            !await kg.DocumentVersions.AnyAsync(v => v.FetchedAt != null), "Legacy review date is not validFrom or fetchedAt; legacy evidence is insufficient for publication");
        Check(await kg.Assertions.AnyAsync(a => a.PredicateCode == "SUGGESTED_VISIT_MINUTES" && a.KnowledgeClass == "planning_assumption" && a.UnitCode == "minute"), "Durations remain explicit planning assumptions");
        Check(!await kg.Policies.AnyAsync(p => p.SourceId != Guid.Empty && (p.AllowFetch || p.AllowModelInference || p.AllowEmbedding || p.AllowTraining)), "Bridge does not grant crawling or model usage rights");
        Check(!await kg.Assertions.AnyAsync(a => a.PredicateCode.Contains("PRICE") || a.PredicateCode.Contains("STAY")), "Property defaults do not become verified hotel policies, prices or availability");
        Check(await kg.Assertions.AnyAsync(a => a.PredicateCode == "LEGACY_KIND" && a.ScalarText == "lodging" && a.KnowledgeClass == "derived"), "Lodging classification records its derivation from listing table rather than claiming an external source");
        var counts = (await kg.Entities.CountAsync(), await kg.Assertions.CountAsync(), await kg.DocumentVersions.CountAsync());
        preview = await service.Import(new(), default); await service.Import(new(true, preview.Preview.PreviewHash), default);
        Check(counts == (await kg.Entities.CountAsync(), await kg.Assertions.CountAsync(), await kg.DocumentVersions.CountAsync()), "Repeated import is idempotent for identities, assertions and evidence snapshots");
        var oldName = await kg.Names.FirstAsync(n => n.Text == "Café Cùng Tên"); oldName.Text = "Overwritten";
        await Reject<InvalidOperationException>(() => kg.SaveChangesAsync(), "Published-history payloads cannot be overwritten through EF"); kg.ChangeTracker.Clear();
        var legacyEntry = await db.LocationCatalogEntries.Include(e => e.Location).SingleAsync(e => e.Id == 1);
        legacyEntry.Location.Name = "Tên mới"; legacyEntry.Revision = "changed"; await db.SaveChangesAsync();
        await Reject<InvalidOperationException>(() => service.Import(new(true, preview.Preview.PreviewHash), default), "Stale preview cannot commit changed legacy data");
        preview = await service.Import(new(), default); await service.Import(new(true, preview.Preview.PreviewHash), default);
        Check(await kg.LegacyBindings.AnyAsync(b => b.LegacyTable == "Locations" && b.LegacyId == 1 && b.EntityId == root) &&
            await kg.Names.AnyAsync(n => n.Text == "Café Cùng Tên") && await kg.Assertions.AnyAsync(a => a.SubjectId == root && a.RecordedTo != null), "Updates keep canonical ID, immutable old name and system history");
        Check((await db.ItineraryDestinations.SingleAsync()).LocationId == 1 && (await db.ItineraryDestinations.SingleAsync()).Notes == "Keep original notes" &&
            await db.Locations.CountAsync() == 3 && await db.Itineraries.CountAsync() == 1, "Bridge preserves application locations, trip IDs, references and notes");
        Check(JsonSerializer.Serialize(await service.Search("Tên mới", 10, default)).Contains(root.ToString()) &&
            !JsonSerializer.Serialize(await service.Search("Café Cùng Tên", 10, default)).Contains(root.ToString()), "Search selects current assertions, not old name payloads");
        var detail = JsonSerializer.Serialize(await service.LegacyDetail("Locations", 1, default));
        Check(detail.Contains("legacy_record") && detail.Contains("https://example.org/venue"), "Editor can trace entity assertions to real legacy snapshot and external reference separately");
        legacyEntry.Kind = "attraction"; await db.SaveChangesAsync(); preview = await service.Import(new(), default);
        Check(preview.Preview.Conflicts.Count == 1, "Semantic type changes require review instead of replacing identity");
        await Reject<InvalidOperationException>(() => service.Import(new(true, preview.Preview.PreviewHash), default), "Type-conflicting import is blocked");
        legacyEntry.Kind = "cafe"; legacyEntry.Location.Name = "Another edit";
        (await db.Locations.SingleAsync(l => l.LocationId == 2)).Name = ""; await db.SaveChangesAsync();
        var beforeFailure = await kg.Assertions.CountAsync(); preview = await service.Import(new(), default);
        await Reject<ArgumentException>(() => service.Import(new(true, preview.Preview.PreviewHash), default), "Invalid later record aborts whole import");
        kg.ChangeTracker.Clear(); Check(await kg.Assertions.CountAsync() == beforeFailure, "Failed batch leaves no partial assertions");
        ContractChecks();
        if (kg.Database.IsSqlServer())
        {
            await Reject<SqlException>(() => kg.Database.ExecuteSqlRawAsync("UPDATE dbo.KgAssertions SET ObjectId = NULL, ScalarType = NULL, ScalarText = NULL, ScalarInteger = NULL"), "SQL rejects invalid object/scalar XOR");
            await Reject<SqlException>(() => kg.Database.ExecuteSqlRawAsync("UPDATE dbo.KgNames SET Text = N'Overwrite'"), "SQL rejects payload mutation outside EF");
            await Reject<SqlException>(() => kg.Database.ExecuteSqlRawAsync("INSERT dbo.KgPositions(EntityId,Latitude,Longitude,Crs,Role,AccuracyMeters) SELECT TOP(1) Id,11.9,108.4,N'EPSG:4326',N'point',NULL FROM dbo.KgEntities WHERE TypeCode=N'BusinessBranch'"), "SQL rejects wrong typed payload outside EF");
            Check(!(await kg.Database.GetPendingMigrationsAsync()).Any(), "KG migrations have their own complete history");
        }
        Console.WriteLine("PASS: KG contract, permissions, provenance, identity, scope, idempotency, versioning, legacy isolation, stale preview, rollback and current search.");
    }
    private static void ContractChecks()
    {
        var o = KgOntology.Default;
        var branch = new KgEntity { Id = Guid.NewGuid(), TypeCode = "BusinessBranch", ContractVersion = o.Version };
        var position = new KgEntity { Id = Guid.NewGuid(), TypeCode = "GeoPosition", ContractVersion = o.Version };
        var context = KgOntology.Context(("positionRole", "point"));
        var a = new KgAssertion { SubjectId = branch.Id, ObjectId = position.Id, PredicateCode = "HAS_POSITION", ContractVersion = o.Version,
            ContextJson = context, ContextHash = KgOntology.Hash(context) };
        Throws(() => o.ValidateAssertion(a, branch, position), "Contract rejects branch coordinate relation without physical place/access scope");
        a.PredicateCode = "HAS_ADDRESS"; Throws(() => o.ValidateAssertion(a, branch, position), "Contract rejects wrong target type");
        a.PredicateCode = "LEGACY_KIND"; a.ObjectId = null; a.ScalarType = "text"; a.ScalarText = "cafe";
        Throws(() => o.ValidateAssertion(a, branch, null), "Contract requires predicate-specific context");
        a.ContextJson = KgOntology.Context(("classificationBasis", "legacy_record")); a.ContextHash = KgOntology.Hash(a.ContextJson); a.ReviewState = "published";
        Throws(() => o.ValidateAssertion(a, branch, null), "KG-1 cannot publish uncertain legacy facts");
    }
    private static void Throws(Action action, string message) { try { action(); } catch (ArgumentException) { return; } throw new Exception(message); }
    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception(message); }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
