using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class DatanlaEvidenceChecks
{
    public static async Task Run()
    {
        var destinations = Page("blogs", Row("khu-du-lich-datanla", "- Giờ mở cửa: 7h30 - 16h30."));
        var tickets = Page("products", Row("ve-tham-quan-thac-datanla", "- Giờ nhận khách: 7h15 - 16h30.<br>Đi bộ khoảng 1 km, 200 bậc thang."),
            Row("xe-truot-thac-1-khu-hoi", "- Giờ nhận khách: 7h15 - 16h30.", price: 130000),
            Row("zipline-1500m", "- Giờ nhận khách: 8h00 - 15h30.", location: 4));
        var activities = Page("blogs", Row("xe-truot-thac-1", "- Giá vé: 90.000 VNĐ/trẻ em - 140.000 VNĐ/người lớn."));
        var inputs = new Dictionary<string, string>
        {
            [DatanlaEvidenceParser.Destinations] = destinations, [DatanlaEvidenceParser.Tickets] = tickets,
            [DatanlaEvidenceParser.Activities] = activities
        };
        var observations = inputs.SelectMany(x => DatanlaEvidenceParser.Parse(x.Key, x.Value)).ToArray();
        var findings = DatanlaEvidenceParser.Findings(observations);
        Check(findings.Single(x => x.Field == "opening_hours").Observations.Single().Value == "07:30–16:30" &&
            findings.Single(x => x.Field == "admission_window" && x.Scope == "falls_1").Observations.Single().Value == "07:15–16:30",
            "opening hours and product admission stay separate");
        Check(findings.Single(x => x.Field == "price_adult" && x.Scope == "xe-truot-thac-1-khu-hoi") is { Status: "conflict", Observations.Length: 2 },
            "different source prices for the same product remain disputed");
        Check(!findings.Any(x => x.Scope == "zipline-1500m") &&
            findings.Single(x => x.Field == "taxi_dropoff").Status == "unknown",
            "exclude unrelated location records and keep taxi access unknown");
        Check(!AddressSourceClient.Allowed("https://dalattourist.com.vn/dat-ve/other") &&
            !AddressSourceClient.Allowed(DatanlaEvidenceParser.Tickets + "?date=2026-11-15"), "the source allowlist matches exact URLs");

        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Catalog:EditorUserIds:0"] = "1", ["KnowledgeGraph:IngestionEnabled"] = "true",
            ["KnowledgeGraph:Wikidata:UserAgent"] = "TravelPlannerKGBot/1 (+https://example.org)"
        }).Build();
        var actor = new HttpContextAccessor { HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1")], "fixture"))
        }};
        var entity = new KgEntity { TypeCode = "Place", ContractVersion = "1.0.0", Visibility = "public" };
        kg.AddRange(entity, new KgPlace { EntityId = entity.Id, PlaceKind = "attraction" },
            new KgLegacyBinding { EntityId = entity.Id, LegacyTable = "LocationCatalogEntries", LegacyId = 7 });
        await kg.SaveChangesAsync();
        db.Locations.Add(new() { LocationId = 7, Name = "Thác Datanla" });
        db.LocationCatalogEntries.Add(new() { Id = 7, LocationId = 7, CityKey = "dalat", Kind = "attraction", Status = "approved", IsActive = true });
        await db.SaveChangesAsync();
        using var http = new HttpClient(new FixtureHttp(inputs));
        var evidence = new KgDatanlaEvidence(kg, db, new CatalogAccess(actor, config), new AddressSourceClient(http, config), config);
        Check(await evidence.Enqueue(default) == "queued" && await evidence.Enqueue(default) == "queued", "duplicate click reuses the queued job");
        await evidence.ExecuteNext(default);
        var status = JsonSerializer.SerializeToElement(await evidence.Read(default));
        Check(status.GetProperty("Status").GetString() == "completed" && status.GetProperty("Report").ValueKind == JsonValueKind.Object,
            "Worker exposes a completed review report");
        var schedule = await kg.ScheduleStates.SingleAsync();
        schedule.NextDueAt = DateTime.UtcNow.AddMinutes(-1);
        await kg.SaveChangesAsync();
        await evidence.Enqueue(default);
        await evidence.ExecuteNext(default);
        Check(await kg.DocumentVersions.CountAsync() == 1 && await kg.Assertions.CountAsync() == 0 && await kg.ReviewDecisions.CountAsync() == 0,
            "identical content is reused and collection publishes no facts");
    }

    private static object Row(string slug, string content, int location = 1, int price = 80000) =>
        new { slug, active = 1, location_id = location, is_maintenance = 0, price, price_child = 50000,
            translations = new[] { new { language_id = 1, content } } };
    private static string Page(string name, params object[] rows)
    {
        var props = new Dictionary<string, object>
        {
            ["locations"] = new[] { new { id = 1, active = 1, slug = "khu-du-lich-datanla" } }, [name] = rows
        };
        return "<div data-page=\"" + WebUtility.HtmlEncode(JsonSerializer.Serialize(new { props })) + "\"></div>";
    }
    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        Console.WriteLine("PASS: " + name);
    }
    private sealed class FixtureHttp(Dictionary<string, string> inputs) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath == "/robots.txt" ? "User-agent: *" : inputs[request.RequestUri.AbsoluteUri])
            });
    }
}
