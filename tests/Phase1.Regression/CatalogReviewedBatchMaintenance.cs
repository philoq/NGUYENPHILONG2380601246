using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Explicit local maintenance only; does not expose an HTTP identity or bypass CatalogAccess.
internal static class CatalogReviewedBatchMaintenance
{
    public sealed record Item(int Id, string Revision, string Name, string SourceUrl, double Latitude, double Longitude, string Note);
    public sealed record Manifest(int EditorId, List<Item> Items);
    public static async Task Run(string path, bool commit)
    {
        var input = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new ArgumentException("Missing reviewed manifest");
        if (input.Items.Count is < 1 or > 30 || input.Items.Select(i => i.Id).Distinct().Count() != input.Items.Count)
            throw new ArgumentException("Manifest requires 1-30 distinct reviewed entries");
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection"), s => s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if (input.EditorId <= 0 || !await db.Users.AnyAsync(u => u.UserId == input.EditorId)) throw new InvalidOperationException("Editor does not exist");
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, input.EditorId.ToString()) }, "LocalReviewedCatalogMaintenance")) } };
        var access = new CatalogAccess(context, config); access.RequireEditor();
        var catalog = new LocationCatalogService(db, access); // Sync once after all reviews, outside catalog writes.
        var graph = new KnowledgeGraphService(kg, db, access, KgOntology.Default);
        var sync = new KgCatalogSynchronizer(graph, access, NullLogger<KgCatalogSynchronizer>.Instance);
        var ids = input.Items.Select(i => i.Id).ToArray();
        var entries = await db.LocationCatalogEntries.Include(e => e.Location).Include(e => e.Aliases).Where(e => ids.Contains(e.Id)).ToListAsync();
        foreach (var i in input.Items)
        {
            var e = entries.SingleOrDefault(e => e.Id == i.Id) ?? throw new InvalidOperationException($"Entry {i.Id} missing");
            if (e.Status != "pending" || e.Revision != i.Revision || e.Location.Name != i.Name || e.SourceUrl != i.SourceUrl ||
                e.VerificationScope != "name_only" || e.CityKey != "dalat" || !e.IsActive ||
                e.Location.Latitude != i.Latitude || e.Location.Longitude != i.Longitude || string.IsNullOrWhiteSpace(i.Note) || i.Note.Length > 1000)
                throw new InvalidOperationException($"Entry {i.Id} no longer matches the reviewed manifest; nothing approved");
            LocationCatalogService.Validate(new CatalogDraft { Name = e.Location.Name, Address = e.Location.Address ?? "", City = e.City,
                Kind = e.Kind, Area = e.Area, SuggestedMinutes = e.SuggestedMinutes, Aliases = e.Aliases.Select(a => a.Name).ToArray(),
                HouseNumber = e.HouseNumber, Street = e.Street, SeedKey = e.SeedKey, SourceUrl = e.SourceUrl,
                SourceReviewedOn = e.SourceReviewedOn, VerificationScope = e.VerificationScope, Latitude = e.Location.Latitude, Longitude = e.Location.Longitude,
                AccessLatitude = e.AccessLatitude, AccessLongitude = e.AccessLongitude, AccessSourceUrl = e.AccessSourceUrl,
                AccessReviewedOn = e.AccessReviewedOn, AccessVehicle = e.AccessVehicle });
        }
        if (!commit) { Console.WriteLine(JsonSerializer.Serialize(new { Committed = false, Validated = entries.Count, Items = input.Items.Select(i => new { i.Id, i.Name }) })); return; }
        var results = new List<object>();
        foreach (var item in input.Items)
        {
            await catalog.Review(item.Id, new(item.Revision, "approve", item.Note), default);
            results.Add(new { item.Id, item.Name, Status = "approved" });
        }
        var projection = await sync.Sync(default);
        Console.WriteLine(JsonSerializer.Serialize(new { Committed = true, Items = results, Sync = projection }));
        if (!projection.Succeeded) throw new InvalidOperationException("Reviews saved; projection needs retry");
    }
}
