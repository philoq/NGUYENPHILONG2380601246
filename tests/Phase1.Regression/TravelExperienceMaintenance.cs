using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.DTOs;

internal static class TravelExperienceMaintenance
{
    const string Dir="docs/evidence/dalat-experiences-20261111";
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    public static async Task Run(string mode, int[]? catalogIds = null)
    {
        if(mode is not ("preview" or "publish" or "verify"))throw new ArgumentException("Use preview, publish or verify.");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new InvalidOperationException("Unexpected database/editor.");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalMaintenance"))}},config);access.RequireEditor();
        var dir = catalogIds == null ? Dir : ".tmp/experience-review-" + string.Join("-", catalogIds.Order());
        Directory.CreateDirectory(dir);var service=new KgTravelProfilePilot(kg,db,access,new KgOperatingReview(kg,db,access));
        if(mode=="preview")
        {
            var preview=await service.Preview(catalogIds:catalogIds);await File.WriteAllTextAsync(dir+"/preview.json",JsonSerializer.Serialize(preview,Json));
            Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,Count=preview.Targets.Length,preview.Token,preview.Targets}));return;
        }
        async Task<object> Fingerprint()
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.Revision,c.Status,c.IsActive,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).ToArrayAsync();
            var policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync();
            var facts=await kg.StagedFacts.AsNoTracking().OrderBy(f=>f.Id).Select(f=>new{f.Id,f.ValueHash,f.Status,f.EvidenceId}).ToArrayAsync();
            var snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync();
            var trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync();
            var destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(t=>t.DestinationId).ToArrayAsync();
            return new{Catalog=KgOntology.Hash(JsonSerializer.Serialize(catalog)),Policies=KgOntology.Hash(JsonSerializer.Serialize(policies)),Facts=KgOntology.Hash(JsonSerializer.Serialize(facts)),
                Snapshots=KgOntology.Hash(JsonSerializer.Serialize(snapshots)),Trips=KgOntology.Hash(JsonSerializer.Serialize(trips)),Destinations=KgOntology.Hash(JsonSerializer.Serialize(destinations))};
        }
        var before=await Fingerprint();Guid[] versions=[];
        if(mode=="publish")
        {
            var preview=JsonSerializer.Deserialize<TravelProfilePreview>(await File.ReadAllTextAsync(dir+"/preview.json"),Json)!;
            await File.WriteAllTextAsync(dir+"/fingerprint-before.json",JsonSerializer.Serialize(before,Json));
            versions=await service.Publish(preview.Token,catalogIds:catalogIds);
            var count=await kg.Assertions.CountAsync();var repeat=await service.Publish(preview.Token,catalogIds:catalogIds);
            if(!versions.SequenceEqual(repeat) || count!=await kg.Assertions.CountAsync())throw new Exception("Repeat publication was not idempotent.");
        }
        var expectedIds = catalogIds ?? KgTravelProfiles.Load().Select(p=>p.CatalogId).ToArray();
        var profiles=await new KgTravelProfiles(kg,db).ForPlanning(expectedIds);
        if(!profiles.Keys.ToHashSet().SetEquals(expectedIds))throw new Exception("Missing reviewed profiles: "+string.Join(",",expectedIds.Except(profiles.Keys)));
        var after=await Fingerprint();if(JsonSerializer.Serialize(before)!=JsonSerializer.Serialize(after))throw new Exception("Protected data changed.");
        if(mode=="verify" && catalogIds==null)
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>c.CityKey=="dalat" && c.Status=="approved" && c.IsActive && (c.Kind=="attraction" || c.Kind=="cafe")).ToArrayAsync();
            var published=catalog.Where(c=>c.Location.Latitude.HasValue && c.Location.Longitude.HasValue).Select(c=>new CuratedDalatPlanner.PublishedPlace(c.Id,c.Location.Name,c.Location.Address??"",c.Kind,c.Location.Latitude!.Value,c.Location.Longitude!.Value,c.SourceUrl,c.SourceReviewedOn?.ToString("yyyy-MM-dd")??"",c.SuggestedMinutes)).ToArray();
            var refs=new KgPublicReferences(kg);var ids=catalog.Select(c=>c.Id).ToArray();
            var identity=await refs.IdentityRisks(ids,default);var operation=await refs.OperationRisks(ids,default);
            var identityNames=catalog.Where(c=>identity.Contains(c.Id)).Select(c=>c.Location.Name).ToArray();var operationNames=catalog.Where(c=>operation.Contains(c.Id)).Select(c=>c.Location.Name).ToArray();
            var samples=new List<object>();
            foreach(var preference in new[]{"thiên nhiên","văn hóa kiến trúc","chụp ảnh","thư giãn"})
            {
                var request=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2,ArrivalTime="06:00",DepartureTime="21:00",Preferences=preference};
                var selection=await new KgPlannerCandidates(db,kg,new KgTravelProfiles(kg,db)).Retrieve(request);
                var plan=CuratedDalatPlanner.Plan(request,published:published,identityRiskNames:identityNames,operationRiskNames:operationNames,candidatePriority:selection.Candidates.Select(c=>c.Name).ToArray(),experienceProfiles:profiles);
                await new PlannerPlaceBinding(db).Apply(request,plan,generatedByCuratedPlanner:true);
                await new TripEstimateService(db).Apply(request,plan);
                var visits=plan.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit").ToArray();
                if(visits.Select(v=>DalatPlanningIdentity.NameKey(v.LocationName)).Distinct().Count()!=visits.Length)throw new Exception("Duplicate enriched visit.");
                foreach(var day in plan.Days)
                {
                    var events=day.Destinations.OrderBy(d=>d.ExpectedArrivalTime).ToArray();
                    for(var i=1;i<events.Length;i++)if(TimeOnly.Parse(events[i-1].ExpectedArrivalTime).ToTimeSpan().TotalMinutes+(events[i-1].DurationMinutes??0)>TimeOnly.Parse(events[i].ExpectedArrivalTime).ToTimeSpan().TotalMinutes)throw new Exception("Overlapping enriched schedule.");
                }
                if(!visits.Any(v=>v.Notes.Contains("Thời lượng gợi ý:")))throw new Exception("Profile failed to reach generated itinerary.");
                samples.Add(new{Preference=preference,Enriched=visits.Count(v=>v.Notes.Contains("Thời lượng gợi ý:")),Selection=selection,Plan=plan});
            }
            await File.WriteAllTextAsync(dir+"/planning-samples.json",JsonSerializer.Serialize(samples,Json));
            Console.WriteLine("Four live-catalog preference scenarios passed binding, estimates, unique visits and non-overlap checks.");
        }
        var checks=new{Mode=mode,Version=KgTravelProfiles.Version,Enabled=profiles.Count,Versions=versions,ExistingDataUnchanged=true,Idempotent=mode=="publish",MetadataOnly=true,TrainedModel=false,Profiles=profiles.Values.OrderBy(p=>p.CatalogId)};
        await File.WriteAllTextAsync(dir+"/"+mode+".json",JsonSerializer.Serialize(checks,Json));
        await File.WriteAllTextAsync(dir+"/fingerprint-after.json",JsonSerializer.Serialize(after,Json));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,Enabled=profiles.Count,ExistingDataUnchanged=true,Idempotent=mode=="publish"}));
    }
}
