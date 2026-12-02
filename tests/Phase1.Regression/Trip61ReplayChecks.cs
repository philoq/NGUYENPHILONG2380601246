using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class Trip61ReplayChecks
{
    private const string Dir="docs/evidence/trip61-replay-20261111";
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    public static async Task Run(string mode)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database for update-index maintenance.");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalMaintenance"))}};
        var access=new CatalogAccess(http,config);access.RequireEditor();
        if(!await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new InvalidOperationException("Local editor identity does not match the authorized account.");
        Directory.CreateDirectory(Dir);
        var trip=await db.Itineraries.AsNoTracking().SingleAsync(t=>t.ItineraryId==61);
        var context=PlannerPlaceBinding.ReadContext(trip.AiPlanningInputJson)??throw new Exception("Missing trip context");
        var saved=await db.PlanSnapshots.AsNoTracking().Where(s=>s.ItineraryId==61).OrderBy(s=>s.CapturedAt).FirstAsync();
        var snapshot=JsonSerializer.Deserialize<TravelPlannerAPI.DTOs.PlanSnapshotPayload>(saved.PayloadJson,Json)!;
        var candidates=snapshot.Candidates!.Value.GetProperty("Candidates").EnumerateArray().ToArray();
        var names=candidates.Select(c=>c.GetProperty("Name").GetString()!).ToArray();
        string[] Risks(string key)=>candidates.Where(c=>c.GetProperty(key).GetBoolean()).Select(c=>c.GetProperty("Name").GetString()!).ToArray();
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>c.Status=="approved" && c.IsActive && c.CityKey=="dalat" && (c.Kind=="attraction" || c.Kind=="cafe")).OrderBy(c=>c.Id).Take(100).ToArrayAsync();
        var published=entries.Where(c=>c.Location.Latitude.HasValue && c.Location.Longitude.HasValue).Select(c=>new CuratedDalatPlanner.PublishedPlace(c.Id,c.Location.Name,c.Location.Address??"",c.Kind,c.Location.Latitude!.Value,c.Location.Longitude!.Value,c.SourceUrl,c.SourceReviewedOn?.ToString("yyyy-MM-dd")??"",c.SuggestedMinutes)).ToArray();
        var plan=CuratedDalatPlanner.Plan(context.Input,published:published,identityRiskNames:Risks("IdentityRisk"),candidatePriority:names,operationRiskNames:Risks("OperationRisk"));
        await new PlannerPlaceBinding(db).Apply(context.Input,plan,true);
        var provider=new NoNetworkProvider();
        var validator=new KgPlannerValidation(kg,db,new KgVisitValidation(kg,db,access),new KgPricingService(kg,db,access),
            new KgRouting(kg,new KgAccessReview(kg,db,access),new KgOperatingEvidence(kg),access,provider));
        await using var rollback=await kg.Database.BeginTransactionAsync();
        await validator.Apply(context.Input,plan);
        var before=JsonSerializer.SerializeToElement(plan,Json);
        await new TripEstimateService(db).Apply(context.Input,plan,true);
        var selection=await new KgPlannerCandidates(db,kg).Retrieve(context.Input);
        plan.KnowledgeSelection=KgPlannerCandidates.Explain(selection,plan,snapshot.Model?.Outcome=="accepted"?"ollama_bounded_rerank":"deterministic",snapshot.Model?.ReturnedIds);
        var lake=plan.Days.SelectMany(d=>d.Destinations).Single(d=>d.LocationName=="Hồ Tuyền Lâm");
        var persisted=await db.Itineraries.AsNoTracking().SingleAsync(t=>t.ItineraryId==61);
        if(persisted.AiPlanningInputJson!=trip.AiPlanningInputJson || db.ChangeTracker.HasChanges())throw new Exception("Replay changed saved trip or has pending writes.");
        if(mode=="after" && lake.ExpectedArrivalTime!="09:15")throw new Exception("Trip 61 waiting regression persists.");
        var report=new{Mode=mode,TripId=61,context.Input.Pace,LakeStart=lake.ExpectedArrivalTime,NetworkCalls=provider.Calls,
            SavedTripUnchanged=true,Before=before,After=plan};
        await File.WriteAllTextAsync(Dir+"/"+mode+".json",JsonSerializer.Serialize(report,Json));
        await rollback.RollbackAsync();
        Console.WriteLine(JsonSerializer.Serialize(new{report.Mode,report.LakeStart,report.NetworkCalls,report.Pace}));
    }
    private sealed class NoNetworkProvider:IKgRouteProvider
    {
        public int Calls;public string Identity=>"readonly-replay";public string Profile=>"readonly";public string Mode=>"car";
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct)
        {Calls++;return Task.FromResult(new KgRouteObservation("unknown",DateTimeOffset.UtcNow,Reason:"replay_no_network"));}
    }
}
