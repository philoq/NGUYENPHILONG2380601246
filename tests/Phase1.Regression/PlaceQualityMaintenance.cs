using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class PlaceQualityMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "samples" or "addresses" or "kinds" or "held-preview" or "verify"))throw new ArgumentException("Unknown quality maintenance mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"QualityDiscoveryMaintenance"))}},config);access.RequireEditor();
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(e=>e.ItineraryId).ToArrayAsync(),Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(e=>e.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Assertions=await kg.Assertions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Links=await kg.SourceLinks.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Decisions=await kg.SupplementFieldDecisions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Reviews=await kg.SupplementReviewBatches.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Policies=await kg.Policies.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();
        var oldTaskIds=mode is "addresses" or "kinds"?await kg.PlaceQualityTasks.AsNoTracking().Select(t=>t.Id).ToArrayAsync():null;
        var oldAttemptIds=mode is "addresses" or "kinds"?await kg.PlaceQualityAttempts.AsNoTracking().Select(a=>a.Id).ToArrayAsync():null;
        async Task<string> QualityHistory()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Tasks=await kg.PlaceQualityTasks.AsNoTracking().Where(t=>oldTaskIds==null || oldTaskIds.Contains(t.Id)).OrderBy(t=>t.Id).ToArrayAsync(),
            Attempts=await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>oldAttemptIds==null || oldAttemptIds.Contains(a.Id)).OrderBy(a=>a.Id).ToArrayAsync()}));
        var qualityBefore=mode!="samples" && !pending.Contains("20261112050000_KgPlaceQualityDiscovery")?await QualityHistory():null;
        if(pending.Any(p=>p is not ("20261112050000_KgPlaceQualityDiscovery" or "20261112060000_KgQualityClassificationV2")))throw new Exception("Unrelated migration pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        object? scanned=null;object? processed=null;object? queue=null;var held=new List<object>();
        if(mode is "samples" or "addresses" or "kinds" or "held-preview" or "verify")
        {
            if(pending.Length>0)throw new Exception("Apply reviewed quality schema first");
            using var http=new HttpClient(OsmSupplementClient.CreateHandler());using var photonHttp=new HttpClient(PhotonClient.CreateHandler());
            var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(http,config),config,[new PhotonProvider(new PhotonClient(photonHttp,config),config)]);
            var staging=new KgSupplementStaging(kg,db,access,previews,config);var review=new KgSupplementReview(kg,db,access,previews,config);
            var service=new KgPlaceQualityService(kg,db,access,previews,staging,config,review:review);
            if(mode=="samples")
            {
                scanned=await service.Scan(new(CatalogIds:[32,33]));processed=await service.Run(new(2));
            }
            if(mode=="addresses")
            {
                scanned=await service.Scan(new(CatalogIds:[4,5,37]));processed=await service.Run(new(3,[4,5,37]));
            }
            if(mode=="kinds")
            {
                scanned=await service.Scan(new(CatalogIds:[8,10,19]));processed=await service.Run(new(3,[8,10,19]));
            }
            queue=await service.Queue();
            if(mode=="held-preview")
            {
                var first=JsonSerializer.SerializeToElement(queue);var total=first.GetProperty("Total").GetInt32();
                for(var page=1;page<=(total+19)/20;page++)
                {
                    var q=page==1?first:JsonSerializer.SerializeToElement(await service.Queue(page));
                    foreach(var row in q.GetProperty("Items").EnumerateArray().Where(r=>r.GetProperty("State").GetString()=="held"))
                    {
                        if(!Guid.TryParse(row.GetProperty("StagingRunId").GetString(),out var runId))continue;
                        var sourceReport=JsonSerializer.SerializeToElement(await staging.Read(runId,default));
                        if(!sourceReport.GetProperty("Readable").GetBoolean())continue;
                        var snapshot=sourceReport.GetProperty("Report").Deserialize<KgSupplementRunBody>()!.Snapshot;
                        held.Add(new{CatalogId=snapshot.Target.CatalogId,Name=snapshot.Target.Name,Address=snapshot.Target.Address,House=snapshot.Target.HouseNumber,Street=snapshot.Target.Street,Difference=KgSupplementDifferences.Explain(snapshot.Target,snapshot.Comparison),
                            Candidates=snapshot.Comparison.Matches.Select(m=>new{m.Source.ExternalId,m.Source.Name,m.Source.Kind,
                                OsmKey=m.Source.Facts.FirstOrDefault(f=>f.Field=="photon.osm_key")?.Value,OsmValue=m.Source.Facts.FirstOrDefault(f=>f.Field=="photon.osm_value")?.Value,
                                m.Source.HouseNumber,m.Source.Street,m.DistanceMeters,m.Issues})});
                    }
                }
            }
        }
        var after=await Protected();if(before!=after)throw new Exception("Quality discovery changed protected catalog, trips, decisions or public KG");
        var qualityAfter=qualityBefore==null?null:await QualityHistory();if(qualityBefore!=qualityAfter)throw new Exception("Read-only reassessment rewrote task history");
        var report=new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,Before=before,After=after,QualityHistoryBefore=qualityBefore,QualityHistoryAfter=qualityAfter,Scan=scanned,Run=processed,Queue=queue,Held=held,AutomaticPublication=false};
        var dir=mode=="kinds"?"docs/evidence/kg6512-kind-mapping-20261112":mode=="addresses"?"docs/evidence/kg6510-address-evidence-20261112":mode=="held-preview"?"docs/evidence/kg6511-held-differences-20261112":"docs/evidence/kg658-quality-classification-20261112";Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        var view=queue==null?(JsonElement?)null:JsonSerializer.SerializeToElement(queue);
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,QualityHistoryUnchanged=qualityBefore==qualityAfter,Scan=scanned,Run=processed,
            CurrentPlaces=view?.GetProperty("CurrentPlaces"),HistoryTasks=view?.GetProperty("HistoryTasks"),Summary=view?.GetProperty("Summary"),
            HeldGroups=held.GroupBy(h=>JsonSerializer.SerializeToElement(h).GetProperty("Difference").GetProperty("Category").GetString()!).ToDictionary(g=>g.Key,g=>g.Count()),
            Selected=view?.GetProperty("Items").EnumerateArray().Where(x=>(mode=="kinds"?new[]{8,10,19}:new[]{4,5,37}).Contains(x.GetProperty("CatalogId").GetInt32())).ToArray(),
            Bus=view?.GetProperty("Items").EnumerateArray().Where(x=>x.GetProperty("CatalogId").GetInt32()==34).ToArray()}));
    }
}
