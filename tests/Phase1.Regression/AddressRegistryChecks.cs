using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressRegistryChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> call,string text)where T:Exception{try{await call();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    sealed class Clock:TimeProvider{public TimeSpan Offset;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UtcNow+Offset;}
    sealed class Handler:HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;var path=request.RequestUri!.AbsolutePath;
            if(path=="/robots.txt")return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            if(path.EndsWith("retryplace",StringComparison.Ordinal))
            {
                var retry=new HttpResponseMessage(HttpStatusCode.TooManyRequests);retry.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(3));return Task.FromResult(retry);
            }
            var n=int.Parse(path["/vi/diem".Length..]);
            var html=n%2==1?$"<title>Điểm {n}</title><p>Địa chỉ: {n} Đường {n}, Đà Lạt</p>":"<title>Địa điểm khác</title><p>Địa chỉ: 99 Đường khác, Đà Lạt</p>";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(html)});
        }
    }
    public static async Task Run()
    {
        AddressProposalChecks.Run();
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:AddressDiscovery:Enabled","true"}}).Build();
        var registry=new AddressSourceRegistry(config);var profile=registry.Read();
        Check(profile.Sources.Length==7 && profile.MaxAttempts==3 && profile.RefreshMinutes==1440,"configured registry provides source scope, publishers and refresh/retry limits");
        config["KnowledgeGraph:AddressDiscovery:Sources:0:Url"]="https://localhost/vi/{slug}";
        await Reject<InvalidOperationException>(()=>Task.FromResult(registry.Read()),"configuration cannot expand the hardened network boundary");config["KnowledgeGraph:AddressDiscovery:Sources:0:Url"]="https://visitlamdong.vn/vi/{slug}";
        Check(registry.Read().Hash==profile.Hash,"restoring identical configuration restores its fingerprint");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        for(var id=1;id<=13;id++)db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,Location=new(){LocationId=id,Name="Điểm "+id,Address=id==11?"Đà Lạt":null,Latitude=11.94,Longitude=108.44},CityKey="dalat",Status=id==12?"pending":"approved",IsActive=true,VerificationScope=id==11?"name_address":"name_only"});
        await db.SaveChangesAsync();
        async Task SeedTask(int id)
        {
            var e=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).SingleAsync(e=>e.Id==id);
            var target=new OsmSupplementTarget(e.Id,e.Revision,e.Location.Name,[],e.Kind,null,null,e.Location.Address,e.Location.Latitude,e.Location.Longitude,[]);
            var json=JsonSerializer.Serialize(new KgQualityTaskBody(KgPlaceQualityService.Rule,target,["missing_address"],["fetch_compare_photon"]));
            kg.PlaceQualityTasks.Add(new(){CatalogId=id,CatalogRevision=e.Revision,ActorId=1,CreatedAt=DateTime.UtcNow,TaskKey=KgOntology.Hash("registry-fixture-"+id),PayloadJson=json,PayloadHash=KgOntology.Hash(json)});await kg.SaveChangesAsync();
        }
        for(var id=1;id<=12;id++)await SeedTask(id);
        var accessContext=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"))}};
        var access=new CatalogAccess(accessContext,config);var handler=new Handler();using var http=new HttpClient(handler);var client=new AddressSourceClient(http,config);
        var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(http,config),config);var staging=new KgSupplementStaging(kg,db,access,previews,config);
        var clock=new Clock();var service=new KgAddressDiscovery(db,kg,access,client,previews,staging,config,clock);
        var before=JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync());
        var queue=JsonSerializer.SerializeToElement(await service.Queue());
        Check(queue.GetProperty("Due").GetInt32()==10 && queue.GetProperty("Items").EnumerateArray().Select(r=>r.GetProperty("CatalogId").GetInt32()).SequenceEqual(Enumerable.Range(1,10)),"automatic candidates exclude complete natural places, pending entries and places without quality tasks");
        await Reject<ArgumentException>(()=>service.Run(new(Limit:4)),"batch limit cannot exceed three places");
        await Reject<ArgumentException>(()=>service.Run(new([1,1])),"duplicate selection cannot double-fetch a place");
        await Reject<ArgumentException>(()=>service.Run(new([1],ExcludeCatalogIds:[1])),"current batch cannot overlap previously processed selection");
        var ids=new List<int>();
        while(ids.Count<10)
        {
            var batch=JsonSerializer.SerializeToElement(await service.Run(new(Limit:Math.Min(3,10-ids.Count),ExcludeCatalogIds:ids.ToArray())));
            Check(batch.GetProperty("Processed").GetInt32() is >=1 and <=3,"each automatic batch respects the three-place bound");
            ids.AddRange(batch.GetProperty("Results").EnumerateArray().Select(r=>r.GetProperty("CatalogId").GetInt32()));
        }
        Check(ids.Count==10 && ids.Distinct().Count()==10 && await kg.AddressDiscoveryRuns.CountAsync()==10,"ten-place run advances without repeating places or changing quality task history");
        var receipts=await kg.AddressDiscoveryRuns.AsNoTracking().OrderBy(r=>r.CatalogId).ToArrayAsync();
        Check(receipts.All(r=>{
            var b=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(r.PayloadJson)!;
            return r.CatalogId%2==1?b.Sources.Length==1 && b.Sources[0].HouseNumber==r.CatalogId.ToString() && b.Sources[0].Street=="Đường "+r.CatalogId:b.Sources.Length==0;
        }),"ten labeled fixtures extract five exact addresses and reject five wrong-title pages");
        var proposalCalls=handler.Calls;
        var preview=JsonSerializer.SerializeToElement(await service.ProposalPreview());
        Check(preview.GetProperty("Counts").GetProperty("review").GetInt32()==5 && preview.GetProperty("Counts").GetProperty("missing").GetInt32()==5,"proposal preview groups all latest receipts before display, not only the first history page");
        Check(handler.Calls==proposalCalls && await kg.AddressDiscoveryRuns.CountAsync()==10 && !preview.GetProperty("AutomaticWrite").GetBoolean(),"proposal preview performs no fetch, approval or receipt write");
        clock.Offset=TimeSpan.FromDays(8);preview=JsonSerializer.SerializeToElement(await service.ProposalPreview());
        Check(preview.GetProperty("Items").EnumerateArray().All(r=>r.GetProperty("Group").GetString()=="unavailable" && r.GetProperty("Sources").GetArrayLength()==0 && r.GetProperty("Proposed").ValueKind==JsonValueKind.Null),"expired latest evidence is hidden without falling back to older receipts");
        clock.Offset=TimeSpan.FromMinutes(6);queue=JsonSerializer.SerializeToElement(await service.Queue());
        Check(queue.GetProperty("Due").GetInt32()==0 && queue.GetProperty("Waiting").GetInt32()==10,"automatic queue waits for refresh rather than reprocessing after the click cache expires");
        var calls=handler.Calls;var cached=await client.Fetch("https://visitlamdong.vn/vi/diem1",default);
        Check(cached.FromCache && cached.FetchedAt==JsonSerializer.Deserialize<KgAddressDiscoveryBody>(receipts[0].PayloadJson)!.Sources[0].FetchedAt && handler.Calls==calls,"HTML cache preserves original fetch time and avoids a repeated source request");
        Check(before==JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync()),"batch source collection preserves all catalog and coordinate values");
        db.LocationCatalogEntries.Add(new(){Id=15,LocationId=15,Location=new(){LocationId=15,Name="Retry Place",Latitude=11.94,Longitude=108.44},CityKey="dalat",Status="approved",IsActive=true});await db.SaveChangesAsync();await SeedTask(15);
        await service.Run(new([15]));var first=await kg.AddressDiscoveryRuns.AsNoTracking().SingleAsync(r=>r.CatalogId==15);
        var firstBody=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(first.PayloadJson)!;
        Check(first.State=="retry" && firstBody.RetryAt>clock.GetUtcNow().UtcDateTime && firstBody.Attempt==1,"transient failure records a due time and first attempt");
        calls=handler.Calls;await service.Run(new([15]));
        Check(handler.Calls==calls && await kg.AddressDiscoveryRuns.CountAsync(r=>r.CatalogId==15)==1,"retry cannot fetch early or add another receipt");
        clock.Offset+=TimeSpan.FromSeconds(31);await service.Run(new([15]));clock.Offset+=TimeSpan.FromSeconds(61);await service.Run(new([15]));
        var last=await kg.AddressDiscoveryRuns.AsNoTracking().Where(r=>r.CatalogId==15).OrderByDescending(r=>r.CreatedAt).FirstAsync();var lastBody=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(last.PayloadJson)!;
        Check(lastBody.Attempt==3 && lastBody.RetryAt==null && lastBody.Reasons.Contains("retry_limit_reached"),"transient failure stops after three attempts in the refresh cycle");
        config["KnowledgeGraph:AddressDiscovery:Sources:0:Enabled"]="false";
        preview=JsonSerializer.SerializeToElement(await service.ProposalPreview());
        Check(preview.GetProperty("Items").EnumerateArray().All(r=>r.GetProperty("Sources").GetArrayLength()==0),"source configuration change prevents disclosure and proposals from prior registry");
        queue=JsonSerializer.SerializeToElement(await service.Queue());
        Check(queue.GetProperty("Due").GetInt32()==0 && queue.GetProperty("Unsupported").GetInt32()==11,"disabling an adapter removes unsupported candidates from automatic fetching");
        Check(JsonSerializer.SerializeToElement(await service.History()).GetProperty("Items").EnumerateArray().Where(r=>r.GetProperty("CatalogId").GetInt32()%2==1 && r.GetProperty("CatalogId").GetInt32()!=15).All(r=>!r.GetProperty("Readable").GetBoolean()),"disabled source also hides historical extracted facts");
        accessContext.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Tests"));
        await Reject<UnauthorizedAccessException>(()=>service.Queue(),"ordinary account cannot inspect candidate queue");
        await Reject<UnauthorizedAccessException>(()=>service.Sources(),"ordinary account cannot inspect source configuration");
        await Reject<UnauthorizedAccessException>(()=>service.ProposalPreview(),"ordinary account cannot inspect address proposals");
    }
}
