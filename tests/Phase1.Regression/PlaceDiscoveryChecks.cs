using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlaceDiscoveryChecks
{
    public static async Task Run(bool live)
    {
        var options = new DbContextOptionsBuilder<TravelPlannerDbContext>();
        var config = live
            ? new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
                .AddJsonFile("appsettings.Development.json", optional: true).AddEnvironmentVariables().Build()
            : new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Catalog:EditorUserIds:0"] = "1",
                ["KnowledgeGraph:Wikidata:UserAgent"] = "DiscoveryTest/1.0 (https://example.org/contact)"
            }).Build();
        if (live) options.UseSqlServer(config.GetConnectionString("DefaultConnection"));
        else options.UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        await using var db = new TravelPlannerDbContext(options.Options);
        var context = new DefaultHttpContext();
        var access = new CatalogAccess(new HttpContextAccessor { HttpContext = context }, config);
        using var photonHttp = new HttpClient(live ? PhotonClient.CreateHandler() : new FixtureHandler(PhotonResponse()));
        var service = new PlaceDiscovery(db, access, new PhotonClient(photonHttp, config), new OsmFactory(live));
        context.User = Principal("999");
        try
        {
            await service.Search("Đà Nẵng", "attraction", "Chùa", default);
            throw new Exception("Ordinary accounts must not be able to discover places.");
        }
        catch (UnauthorizedAccessException) { }

        if (!live)
        {
            db.LocationCatalogEntries.Add(new()
            {
                Location = new() { Name = "Chùa trong danh mục" }, Status = "pending", CityKey = "danang",
                NormalizedName = "chuatrongdanhmuc",
                Aliases = [new() { Name = "Chùa đã có", NormalizedName = "chuadaco" }]
            });
            await db.SaveChangesAsync();
        }
        context.User = Principal("1");
        var result = await service.Search("Đà Nẵng", "attraction", "Chùa", default);
        if (result.SourceError is not null) throw new Exception(result.SourceError);
        if (result.Items.Length is < 1 or > 10 || result.Items.Any(item =>
                !item.Locality.Contains("Đà Nẵng", StringComparison.Ordinal) ||
                !item.OsmUrl.StartsWith("https://www.openstreetmap.org/", StringComparison.Ordinal)))
            throw new Exception("Discovery must return at most ten local places with valid source links.");
        if (!live && (result.Items.Length != 10 || result.Items[0].Name != "Chùa số 10" ||
            result.Items[0].WebsiteUrl != "https://example.org/chua" ||
            result.Items.Select(item => item.Name).Distinct().Count() != 10 ||
            await db.LocationCatalogEntries.CountAsync() != 1))
            throw new Exception("Catalog aliases, wrong municipality and object type, duplicate identities, or read-only behavior failed.");
        Console.WriteLine($"PASS discovery ({result.Items.Length} places)");
        if (live)
        {
            foreach (var item in result.Items)
            {
                LocationCatalogService.Validate(item.Draft);
                Console.WriteLine($"{item.Name} | {item.Draft.Address} | {item.Draft.VerificationScope}");
            }
            return;
        }

        var selected = result.Items[0].Draft;
        var catalog = new LocationCatalogService(db, access);
        await catalog.Import(new([selected], Commit: true), default);
        await catalog.Import(new([selected], Commit: true), default);
        var pending = await db.LocationCatalogEntries.AsNoTracking().Include(entry => entry.Location)
            .Include(entry => entry.Aliases).SingleAsync(entry => entry.SeedKey == "osm:node:10");
        if (pending.Status != "pending" || pending.Location.Name != "Chùa số 10" ||
            pending.Location.Address != "10 Lê Duẩn, Hải Châu, Đà Nẵng" || pending.City != "Đà Nẵng" ||
            pending.Kind != "attraction" || pending.SourceUrl != result.Items[0].OsmUrl ||
            pending.SourceReviewedOn is null || pending.VerificationScope != "name_only" ||
            pending.Aliases.Select(alias => alias.Name).Single() != "Pagoda 10" ||
            await db.LocationCatalogAudits.CountAsync() != 1 ||
            (await catalog.Search(selected.Name, selected.City, 10, default)).Count != 0)
            throw new Exception("Discovery selection must create one complete pending catalog entry without public visibility.");
        Console.WriteLine("PASS selected discovery imports one pending record with source fields and no duplicate");
    }

    private static ClaimsPrincipal Principal(string id) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], "Test"));

    private static string PhotonResponse()
    {
        object Feature(long id, string name, string city = "Đà Nẵng", string value = "place_of_worship") =>
            new { properties = new { name, city, district = "Hải Châu", countrycode = "VN", osm_key = "amenity", osm_value = value,
                osm_type = "N", osm_id = id, housenumber = id.ToString(), street = "Lê Duẩn" } };
        var excluded = new[] { Feature(1, "Chùa đã có"), Feature(2, "Chùa nơi khác", "Huế"), Feature(3, "Chùa trùng tên quán", value: "cafe") };
        return JsonSerializer.Serialize(new { features = excluded.Concat([Feature(10, "Chùa số 10"), Feature(11, "Chùa số 10")])
            .Concat(Enumerable.Range(12, 12).Select(id => Feature(id, $"Chùa số {id}"))) });
    }

    private sealed class OsmFactory(bool live) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => live ? new HttpClient { Timeout = TimeSpan.FromSeconds(4) } :
            new HttpClient(new FixtureHandler("""{"elements":[{"type":"node","id":10,"tags":{"website":"https://example.org/chua","name:en":"Pagoda 10"}}]}"""));
    }

    private sealed class FixtureHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
