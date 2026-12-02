using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlaceNameSearchChecks
{
    public static async Task RunAsync()
    {
        foreach (var (number, roman) in new[] { (1,"I"),(2,"II"),(3,"III"),(4,"IV"),(9,"IX"),(11,"XI") })
        {
            Check(PlaceNameSearch.Matches($"Dinh {number}", $"Dinh {roman} Đà Lạt", true), "Arabic/Roman name equivalence");
            Check(PlaceNameSearch.Matches($"DINH {roman}", $"Dinh {number}", true), "Roman/Arabic name equivalence");
            Check(!PlaceNameSearch.Matches("Dinh I", $"Dinh {number + 1}"), "Explicit ordinal cannot match a different number");
        }
        Check(PlaceNameSearch.DinhOrdinal("Dinh Ibis") == null && !PlaceNameSearch.Matches("Dinh I", "Dinh Ibis"), "Roman I is not the prefix of Ibis");
        Check(!PlaceNameSearch.Matches("Dinh II", "Dinh III") && !PlaceNameSearch.Matches("Dinh 1", "Dinh 11"), "Ordinal comparisons do not use substring matching");
        Check(PlaceNameSearch.Rank("Dinh 1", "Dinh II", new[] { "Dinh I" }) == null, "A contradictory alias cannot override the primary ordinal");
        Check(LocationCatalogService.Key("Dinh I") == "dinhi" && LocationCatalogService.Key("Dinh II") == "dinhii", "Identity/storage keys remain unchanged");
        Check(PlaceNameSearch.DinhOrdinal("14/2") == null && PlaceNameSearch.Key("14/2") == LocationCatalogService.Key("14/2"), "House numbers retain the existing storage normalization and are not romanized");
        var mapOne = new MapPlace("Dinh I Đà Lạt", "", 11.94, 108.44, "node", 1);
        var mapTwo = mapOne with { Name = "Dinh II Đà Lạt", OsmId = 2 };
        Check(PlaceSearchPolicy.Matches("Dinh 1", mapOne) && !PlaceSearchPolicy.Matches("Dinh I", mapTwo), "Geocoder results reject the wrong dinh");
        Check(PlaceSearchPolicy.Queries("Dinh 2", false).Any(q => q == "dinh ii"), "Geocoder retry includes an equivalent Roman spelling");

        var options = new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new TravelPlannerDbContext(options);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1") }, "Test")) } };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Catalog:EditorUserIds:0"] = "1" }).Build();
        var access = new CatalogAccess(accessor, config); var catalog = new LocationCatalogService(db, access);
        async Task<LocationCatalogEntry> Add(string name, string[]? aliases = null)
        {
            await catalog.Import(new(new() { new CatalogDraft { Name = name, City = "Đà Lạt", SourceUrl = "https://example.org/palace",
                SourceReviewedOn = new(2026, 10, 18), Aliases = aliases ?? Array.Empty<string>() } }, true), default);
            var entry = await db.LocationCatalogEntries.Include(e => e.Location).SingleAsync(e => e.Location.Name == name);
            await catalog.Review(entry.Id, new(entry.Revision, "approve", "Test fixture only"), default); return entry;
        }
        var two = await Add("Dinh II Đà Lạt"); var three = await Add("Dinh III Đà Lạt");
        Check((await catalog.Search("Dinh I", "Đà Lạt", 10, default)).Count == 0 && (await catalog.Search("Dinh 1", null, 10, default)).Count == 0,
            "Missing Dinh I does not fall back to Dinh II or III");
        var one = await Add("Dinh I Đà Lạt");
        foreach (var query in new[] { "Dinh I", "Dinh 1", "dinh1", "DINH I", "Dinh 01", "Dinh số 1", "Dinh 1 Đà Lạt" })
        {
            var result = await catalog.Search(query, null, 10, default);
            Check(result.Count == 1 && result[0].LocationId == one.LocationId, "Dinh I variants return only its own ID: " + query);
        }
        foreach (var query in new[] { "Dinh II", "Dinh 2", "Dinh2", "Dinh số 2" })
        {
            var result = await catalog.Search(query, null, 10, default);
            Check(result.Count == 1 && result[0].LocationId == two.LocationId, "Dinh II variants return only its own ID: " + query);
        }
        Check((await catalog.Search("Dinh 3", null, 10, default)).Single().LocationId == three.LocationId, "Dinh III/3 remains distinct");
        Check((await catalog.Search("Dinh 11", null, 10, default)).Count == 0, "Unknown Dinh 11 does not return Dinh I");
        await Add("Bảo tàng Dinh I");
        Check((await catalog.Search("Dinh 1", null, 1, default)).Single().LocationId == one.LocationId, "Exact equivalent name outranks a longer related name");
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var knowledge = new KnowledgeGraphService(kg, db, access, KgOntology.Default);
        await knowledge.InitializeContract(default);
        var preview = await knowledge.Import(new(), default); await knowledge.Import(new(true, preview.Preview.PreviewHash), default);
        foreach (var query in new[] { "Dinh I", "Dinh 1", "Dinh II", "Dinh 2" })
        {
            var value = System.Text.Json.JsonSerializer.SerializeToElement(await knowledge.Search(query, 1, default));
            Check(value.GetArrayLength() == 1 && value[0].GetProperty("Name").GetString() == (PlaceNameSearch.DinhOrdinal(query) == 1 ? "Dinh I Đà Lạt" : "Dinh II Đà Lạt"),
                "Canonical KG search applies ordinal filtering and exact ranking: " + query);
        }
        Console.WriteLine("PASS: Dinh I/1, II/2, III/3, exact ranking, missing identity, aliases, geocoder and immutable search keys.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
