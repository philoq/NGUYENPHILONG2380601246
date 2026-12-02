using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePublicationLivePreview
{
    // Local maintenance check only: never publishes, approves, alters schema or sends a network source request.
    public static async Task Run()
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        var editor = config.GetSection("Catalog:EditorUserIds").Get<int[]>()?.FirstOrDefault() ?? 0;
        if (editor <= 0) throw new InvalidOperationException("No configured local catalog editor.");
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, editor.ToString()) }, "LocalReadOnlyMaintenance")) } };
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        var service = new KgPublicationService(kg, db, new CatalogAccess(context, config));
        var ids = await kg.StagedEntities.Where(e => !kg.StagedEntities.Any(n => n.SourceId == e.SourceId && n.ExternalId == e.ExternalId && n.CreatedAt > e.CreatedAt))
            .OrderBy(e => e.Label).Take(30).Select(e => e.Id).ToListAsync();
        var result = await service.Preview(ids, default);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result.Select(p => new { p.Label, p.ExternalId, p.Blockers, MatchCount = p.Matches.Count,
            CanCreate = p.Blockers.Length == 0 && p.Matches.Count == 0 && p.PublishedCatalogId == null, p.PublishedCatalogId })));
    }
}
