using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlannerRecoveryLiveChecks
{
    public static async Task Run()
    {
        var json=new JsonSerializerOptions{WriteIndented=true,PropertyNameCaseInsensitive=true};
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new Exception("Unexpected DB");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalReplay"))}},config);access.RequireEditor();
        var hotel=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).SingleAsync(c=>c.Status=="approved" && c.IsActive && c.Location.Name=="Dalat Palace Hotel");
        var bus=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>c.Status=="approved" && c.IsActive && c.Location.Name.Contains("Bến xe liên tỉnh Đà Lạt")).FirstAsync();
        var input=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,11,12),NumberOfDays=3,NumberOfPeople=2,ArrivalTime="09:00",DepartureTime="14:00",CheckInTime="14:00",CheckOutTime="11:00",CanStoreLuggage=true,AccommodationCatalogId=hotel.Id,ArrivalCatalogId=bus.Id,DepartureCatalogId=bus.Id};
        var binding=new PlannerPlaceBinding(db);await binding.ResolveInput(input);
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>c.Status=="approved" && c.IsActive && c.CityKey=="dalat" && (c.Kind=="attraction" || c.Kind=="cafe")).OrderBy(c=>c.Id).Take(100).ToArrayAsync();
        var published=entries.Where(c=>c.Location.Latitude.HasValue && c.Location.Longitude.HasValue).Select(c=>new CuratedDalatPlanner.PublishedPlace(c.Id,c.Location.Name,c.Location.Address??"",c.Kind,c.Location.Latitude!.Value,c.Location.Longitude!.Value,c.SourceUrl,c.SourceReviewedOn?.ToString("yyyy-MM-dd")??"",c.SuggestedMinutes)).ToArray();
        var profile=await new KgTravelProfiles(kg,db).ForPlanning(entries.Select(c=>c.Id).ToArray());var refs=new KgPublicReferences(kg);
        var risks=await refs.IdentityRisks(entries.Select(c=>c.Id).ToArray(),default);var operations=await refs.OperationRisks(entries.Select(c=>c.Id).ToArray(),default);
        var preferredIds=new[]{39,1,5,35,2,37,36,38,10,3,7,9,4,13,14,18,19,11,40,8,12,15,16,17};
        var priority=preferredIds.Select(id=>entries.Single(c=>c.Id==id).Location.Name).ToArray();
        var provider=new NoNetwork();var validator=new KgPlannerValidation(kg,db,new KgVisitValidation(kg,db,access),new KgPricingService(kg,db,access),new KgRouting(kg,new KgAccessReview(kg,db,access),new KgOperatingEvidence(kg),access,provider));
        var beforeTrips=await db.Itineraries.CountAsync();var beforeSnapshots=await db.PlanSnapshots.CountAsync();
        await using var rollback=await kg.Database.BeginTransactionAsync();var attempts=0;var trials=new List<AiItineraryResponse>();AiItineraryResponse? anchors=null;
        async Task<AiItineraryResponse> Build(IReadOnlyCollection<string>? excluded=null)
        {
            attempts++;
            var plan=CuratedDalatPlanner.Plan(input,published:published,identityRiskNames:entries.Where(c=>risks.Contains(c.Id)).Select(c=>c.Location.Name).ToArray(),candidatePriority:priority,operationRiskNames:entries.Where(c=>operations.Contains(c.Id)).Select(c=>c.Location.Name).ToArray(),experienceProfiles:profile,estimateExcludedNames:excluded);
            await binding.Apply(input,plan,true);await validator.Apply(input,plan);
            if(excluded!=null && anchors!=null)PlannerRecovery.RestoreAnchors(anchors,plan);
            await new TripEstimateService(db).Apply(input,plan,true,preserveFixedMeals:excluded!=null);trials.Add(plan);return plan;
        }
        var before=await Build();anchors=before;var after=await PlannerRecovery.Improve(input,before,names=>Build(names));
        var countBefore=before.Days.Sum(d=>d.Destinations.Count(v=>v.ActivityType=="visit"));var countAfter=after.Days.Sum(d=>d.Destinations.Count(v=>v.ActivityType=="visit"));
        if(countAfter<countBefore || after.Estimation!.NeedsAdjustment || await db.Itineraries.CountAsync()!=beforeTrips || await db.PlanSnapshots.CountAsync()!=beforeSnapshots || db.ChangeTracker.HasChanges())throw new Exception("Recovery replay violated safeguards");
        foreach(var day in after.Days)
        {
            var activities=day.Destinations.OrderBy(d=>d.ExpectedArrivalTime).ToArray();
            for(var i=1;i<activities.Length;i++)if(TimeOnly.Parse(activities[i-1].ExpectedArrivalTime).ToTimeSpan().TotalMinutes+activities[i-1].DurationMinutes>TimeOnly.Parse(activities[i].ExpectedArrivalTime).ToTimeSpan().TotalMinutes)throw new Exception("Overlap after recovery");
        }
        var grid5=after.Days.SelectMany(d=>d.Destinations).All(d=>TimeOnly.Parse(d.ExpectedArrivalTime).Minute%5==0 && d.DurationMinutes%5==0);
        if(!grid5)throw new Exception("Generated sample lost five-minute allocation grid");
        var saveClone=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(after,json),json)!;
        await new TripEstimateService(db).Apply(input,saveClone,true,saving:true);
        if(TripEstimateService.ScheduleKey(saveClone)!=TripEstimateService.ScheduleKey(after))throw new Exception("Save estimate altered recovered timeline");
        Directory.CreateDirectory("docs/evidence/planner-recovery-20261111");
        await File.WriteAllTextAsync("docs/evidence/planner-recovery-20261111/live-replay.json",JsonSerializer.Serialize(new{Input=input,Attempts=attempts,BeforeVisits=countBefore,AfterVisits=countAfter,Before=before,After=after,Trials=trials,Grid5=grid5,SaveRevalidationTimelineUnchanged=true,ExistingTripsUnchanged=true,ModelInferenceCalls=0},json));
        await rollback.RollbackAsync();Console.WriteLine(JsonSerializer.Serialize(new{Attempts=attempts,BeforeVisits=countBefore,AfterVisits=countAfter,ExistingTripsUnchanged=true}));
    }
    sealed class NoNetwork:IKgRouteProvider
    {
        public string Identity=>"recovery-replay";public string Profile=>"readonly";public string Mode=>"car";
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct)=>Task.FromResult(new KgRouteObservation("unknown",DateTimeOffset.UtcNow,Reason:"replay_no_network"));
    }
}
