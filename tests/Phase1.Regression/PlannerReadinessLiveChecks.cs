using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlannerReadinessLiveChecks
{
    public static async Task Run()
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true)
            .AddEnvironmentVariables().AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Provider"] = "deterministic" }).Build();
        var connection = config.GetConnectionString("DefaultConnection");
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddDbContext<TravelPlannerDbContext>(o => o.UseSqlServer(connection).AddInterceptors(new RejectWrites()));
        services.AddDbContext<KnowledgeGraphDbContext>(o => o.UseSqlServer(connection, x => x.MigrationsHistoryTable("__KgMigrationsHistory")).AddInterceptors(new RejectWrites()));
        services.AddKnowledgeGraphServices();
        services.AddScoped<IKgRouteProvider, OfflineRoute>();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<TravelPlannerDbContext>();
        if (db.Database.GetDbConnection().Database != "TravelPlannerDB") throw new Exception("Unexpected database");
        using var http = new HttpClient(new OfflineHttp());
        var model = new GeminiService(http, config);
        var planner = new AiItineraryService(db, model, knowledge: sp.GetRequiredService<KgPlannerValidation>(),
            candidates: sp.GetRequiredService<KgPlannerCandidates>(), profiles: sp.GetRequiredService<KgTravelProfiles>(),
            supplements: sp.GetRequiredService<KgApprovedPlaceFields>());
        var date = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(1);
        var report = await sp.GetRequiredService<KgPlannerReadiness>().Read(date, default);
        var generated = await planner.GenerateItineraryAsync(KgPlannerReadiness.Sample(date))
            ?? throw new Exception("The sample did not generate a plan");
        if (report.KnowledgeStatus != "available" || generated.KnowledgeSelection?.Status != "available")
            throw new Exception("KG unavailable in the sample");
        if (!report.RetrievedCatalogIds.SequenceEqual(generated.RetrievedCatalogIds) ||
            !report.RankingCatalogIds.SequenceEqual(model.LastRankingTrace!.AllowedIds) ||
            !report.SchedulerPool.SequenceEqual(generated.PlannerPool))
            throw new Exception("Admin candidate IDs, scheduler pool or model input differ from actual generation");

        var eligibleIds = report.Rows.Where(r => r.HoldReason == null).Select(r => r.CatalogId).ToHashSet();
        if (eligibleIds.Count == 0 || !generated.KnowledgeSelection.SelectedCatalogIds.All(eligibleIds.Contains))
            throw new Exception("Generated catalog visits do not match eligible rows");

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            report.VisitDate, report.CatalogTotal, report.RetrievedCatalogIds, report.RankingCatalogIds,
            Eligible = eligibleIds.Order().ToArray(),
            Held = report.Rows.Where(r => r.HoldReason != null).Select(r => new { r.CatalogId, r.Name, r.HoldReason }),
            Scheduled = generated.KnowledgeSelection.SelectedCatalogIds,
            Gaps = report.Rows.Where(r => r.HoldReason == null).GroupBy(r => new { r.Hours, r.Price, r.Access })
                .Select(g => new { g.Key, Count = g.Count() })
        }));
    }

    private sealed class OfflineHttp : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new Exception("External HTTP is forbidden in this acceptance check");
    }

    private sealed class OfflineRoute : IKgRouteProvider
    {
        public string Identity => "readiness-offline";
        public string Mode => "none";
        public string Profile => "offline";
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint from, KgAccessEndpoint to, CancellationToken ct)
            => throw new Exception("External routing is forbidden in this acceptance check");
    }

    private sealed class RejectWrites : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new Exception("Database writes are forbidden in this acceptance check");
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
            => throw new Exception("Database writes are forbidden in this acceptance check");
    }
}
