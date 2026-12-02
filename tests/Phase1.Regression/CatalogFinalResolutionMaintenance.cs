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

internal static class CatalogFinalResolutionMaintenance
{
    public sealed record Update(int Id, string Revision, CatalogDraft Draft, string Note, JsonElement Evidence);
    public sealed record Archive(int Id, string Revision, string Note);
    public sealed record Branch(CatalogDraft Draft, string Note, JsonElement Evidence);
    public sealed record Manifest(int EditorId, List<Update> Updates, List<Archive> Archives, List<Branch> Branches, List<KgLakeContext> Lakes);
    public static async Task Run(string path, bool commit)
    {
        var m = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new ArgumentException("Missing manifest");
        if (m.Updates.Count + m.Archives.Count > 30 || m.Branches.Count > 10 || m.Lakes.Count > 10) throw new ArgumentException("Resolution batch exceeds local maintenance limits");
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection"), s => s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if (m.EditorId <= 0 || !await db.Users.AnyAsync(u => u.UserId == m.EditorId)) throw new InvalidOperationException("Editor not found");
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, m.EditorId.ToString()) }, "LocalFinalCatalogResolution")) } };
        var access = new CatalogAccess(accessor, config); access.RequireEditor();
        var catalog = new LocationCatalogService(db, access);
        var graph = new KnowledgeGraphService(kg, db, access, KgOntology.Default);
        foreach (var u in m.Updates)
        {
            LocationCatalogService.Validate(u.Draft);
            var e = await db.LocationCatalogEntries.Include(e => e.Location).SingleAsync(e => e.Id == u.Id);
            if (e.Status != "pending" || e.Revision != u.Revision || e.Location.Name != u.Draft.Name || e.Kind != u.Draft.Kind || e.City != u.Draft.City ||
                e.Location.Latitude.HasValue && (e.Location.Latitude != u.Draft.Latitude || e.Location.Longitude != u.Draft.Longitude))
                throw new InvalidOperationException($"Entry {u.Id} changed; existing geographic points must be preserved");
        }
        foreach (var a in m.Archives)
        {
            var e = await db.LocationCatalogEntries.SingleAsync(e => e.Id == a.Id);
            if (e.Revision != a.Revision || e.Status != "pending" || string.IsNullOrWhiteSpace(a.Note)) throw new InvalidOperationException("Archive manifest changed");
        }
        foreach (var b in m.Branches)
        {
            LocationCatalogService.Validate(b.Draft);
            if (string.IsNullOrWhiteSpace(b.Draft.SeedKey) || await db.LocationCatalogEntries.AnyAsync(e => e.SeedKey == b.Draft.SeedKey)) throw new InvalidOperationException("Branch already exists; review instead of duplicating");
        }
        if (!commit) { Console.WriteLine(JsonSerializer.Serialize(new { Committed = false, Updates = m.Updates.Count, Archives = m.Archives.Count, Branches = m.Branches.Count, LakeContexts = m.Lakes.Count })); return; }
        async Task Evidence(int id, string note, JsonElement evidence)
        {
            db.LocationCatalogAudits.Add(new() { EntryId = id, ActorId = m.EditorId, Action = "six_item_resolution_v1", After = JsonSerializer.Serialize(new { note, evidence }), CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        foreach (var u in m.Updates)
        {
            await catalog.Update(u.Id, new(u.Revision, u.Draft), default);
            await Evidence(u.Id, u.Note, u.Evidence);
            var e = await db.LocationCatalogEntries.SingleAsync(e => e.Id == u.Id);
            await catalog.Review(e.Id, new(e.Revision, "approve", u.Note), default);
        }
        foreach (var a in m.Archives) await catalog.Review(a.Id, new(a.Revision, "archive", a.Note), default);
        var newBranches = new List<object>();
        foreach (var b in m.Branches)
        {
            await catalog.Import(new(new() { b.Draft }, true), default);
            var e = await db.LocationCatalogEntries.SingleAsync(e => e.SeedKey == b.Draft.SeedKey);
            await Evidence(e.Id, b.Note, b.Evidence);
            await catalog.Review(e.Id, new(e.Revision, "approve", b.Note), default);
            newBranches.Add(new { e.Id, e.LocationId, b.Draft.Name });
        }
        var sync = await new KgCatalogSynchronizer(graph, access, NullLogger<KgCatalogSynchronizer>.Instance).Sync(default);
        if (!sync.Succeeded) throw new InvalidOperationException("Catalog resolutions saved; KG projection needs retry");
        foreach (var a in m.Archives)
        {
            var binding = await kg.LegacyBindings.SingleAsync(b => b.LegacyTable == "LocationCatalogEntries" && b.LegacyId == a.Id);
            (await kg.Entities.SingleAsync(e => e.Id == binding.EntityId)).Lifecycle = "retired";
        }
        await kg.SaveChangesAsync();
        var contexts = new List<object>();
        foreach (var lake in m.Lakes) contexts.Add(await new KgLakeContextService(kg, access).Record(lake, default));
        Console.WriteLine(JsonSerializer.Serialize(new { Committed = true, Approved = m.Updates.Select(u => u.Id), Archived = m.Archives.Select(a => a.Id), Branches = newBranches, LakeContexts = contexts, Sync = sync }));
    }
}
