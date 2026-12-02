using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressDiscoveryChecks
{
    internal const string Tourism="<title>Thiền viện Trúc Lâm</title><p>Địa chỉ: Trúc Lâm Yên Tử, Đà Lạt, Lâm Đồng</p><footer><p>Địa chỉ: 36 Trần Phú, Đà Lạt</p></footer>";
    internal const string Directory="<table><tr><td>6</td><td><a href=\"https://giaophandalat.com/gioi-thieu-hinh-anh-nha-tho-du-sinh-da-lat.html\">DU SINH</a></td><td>1.500</td><td>12, Huyền Trân Công Chúa, Ðà Lạt</td></tr></table>";
    internal const string Detail="<title>Giới Thiệu Hình Ảnh Nhà Thờ Du Sinh - Đà Lạt - Giáo Phận Đà Lạt</title><em>Địa Chỉ: </em><strong>39, Thánh Tâm, Ðà Lạt</strong>";
    internal const string Approach="<h1>Thiền viện Trúc Lâm Đà Lạt: Hướng dẫn tham quan</h1><h2>Cách di chuyển tới Thiền viện Trúc Lâm Đà Lạt</h2><p>Lộ trình: đi theo biển chỉ dẫn rẽ vào đường Trúc Lâm Yên Tử.</p><h2>Nội dung khác</h2>";
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> call,string text)where T:Exception{try{await call();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    internal sealed class Handler:HttpMessageHandler
    {
        public int Calls;
        public string? Robots;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            Calls++;var path=r.RequestUri!.AbsolutePath;
            if(path=="/robots.txt")return Task.FromResult(new HttpResponseMessage(Robots==null?HttpStatusCode.NotFound:HttpStatusCode.OK){Content=new StringContent(Robots??"")});
            var body=r.RequestUri.ToString()==AddressSourceClient.BuddhistApproachUrl?Approach:path.Contains("thienvientruclam")?Tourism:r.RequestUri.ToString()==AddressSourceClient.DirectoryUrl?Directory:path.Contains("gioi-thieu-hinh-anh")?Detail:null;
            return Task.FromResult(new HttpResponseMessage(body==null?HttpStatusCode.NotFound:HttpStatusCode.OK){Content=new StringContent(body??"")});
        }
    }
    sealed class Clock:TimeProvider{public TimeSpan Offset;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UtcNow+Offset;}
    public static async Task Run()
    {
        var at=DateTime.UtcNow;
        var tourism=AddressSourceParser.Tourism(Tourism,"https://visitlamdong.vn/vi/thienvientruclam","Thiền viện Trúc Lâm",at)!;
        Check(tourism.Street=="Trúc Lâm Yên Tử" && tourism.HouseNumber==null,"tourism parser extracts the place address and excludes publisher footer");
        Check(AddressSourceParser.Tourism(Tourism.Replace("Trúc Lâm Yên Tử, Đà Lạt, Lâm Đồng","Đà Lạt, Lâm Đồng"),tourism.Url,tourism.Name,at)==null,"city-only address does not turn the city name into a street");
        Check(AddressSourceParser.Tourism(Tourism,"https://visitlamdong.vn/vi/thienvientruclam","Thiền viện Vạn Hạnh",at)==null,"different place title cannot supply an address");
        Check(AddressSourceParser.Tourism(Tourism.Replace("<footer>","<p>Địa chỉ: Trần Phú, Đà Lạt</p><footer>"),tourism.Url,tourism.Name,at)==null,"multiple main address fields remain ambiguous");
        Check(AddressSourceParser.Tourism("<title>Thiền viện Trúc Lâm</title><footer><p>Địa chỉ: 36 Trần Phú, Đà Lạt</p></footer>",tourism.Url,tourism.Name,at)==null,"footer-only address cannot be attributed to the place");
        var directory=AddressSourceParser.DioceseDirectory(Directory,"Nhà thờ Du Sinh",at);
        Check(directory.Fact?.HouseNumber=="12" && directory.Fact.Street=="Huyền Trân Công Chúa" && directory.DetailUrl!=null,"directory finds the named row and preserves numbered street evidence");
        Check(AddressSourceParser.DioceseDirectory(Directory.Replace("DU SINH","DU SINH 2"),"Nhà thờ Du Sinh",at).Fact==null,"directory matching preserves branch numbers");
        Check(AddressSourceParser.DioceseDirectory(Directory.Replace("</a>","</a><a href=\"https://giaophandalat.com/gioi-thieu-hinh-anh-nha-tho-another.html\"></a>"),"Nhà thờ Du Sinh",at).DetailUrl==null,"multiple directory links do not select an arbitrary detail page");
        var detail=AddressSourceParser.DioceseDetail(Detail,directory.DetailUrl!,"Nhà thờ Du Sinh",at)!;
        Check(detail.HouseNumber=="39" && detail.Street=="Thánh Tâm","linked page can expose a conflicting address rather than overwriting the directory");
        Check(KgAddressDiscovery.Assess([directory.Fact!,detail],"Huyền Trân Công Chúa")=="source_conflict","conflicting pages from the same publisher remain held");
        Check(KgAddressDiscovery.Assess([tourism],"Trần Thánh Tông")=="photon_conflict","different street in tourism source and Photon is not silently reconciled");
        Check(KgAddressDiscovery.Assess([tourism,tourism with{Url="https://visitlamdong.vn/vi/another"}],tourism.Street)=="single_publisher","two pages of one publisher are not independent corroboration");
        Check(KgAddressDiscovery.Assess([tourism with{Street="Đường 3-4"},tourism with{Street="Đường 34"}],"Đường 34")=="source_conflict","source consensus does not erase street punctuation");
        Check(KgAddressDiscovery.Assess([],null)=="source_unavailable","missing source does not become invented evidence");
        var approach=AddressSourceParser.BuddhistApproach(Approach,AddressSourceClient.BuddhistApproachUrl,"Thiền viện Trúc Lâm",at)!;
        Check(approach.Role=="approach_road_reference" && approach.Street=="Trúc Lâm Yên Tử" && approach.Address=="","approach section creates a road reference rather than a postal address");
        Check(AddressSourceParser.BuddhistApproach(Approach,approach.Url,"Thiền viện Vạn Hạnh",at)==null,"approach parser rejects another monastery");
        Check(AddressSourceParser.BuddhistApproach(Approach.Replace("Cách di chuyển tới","Giới thiệu về"),approach.Url,"Thiền viện Trúc Lâm",at)==null,"street mention outside travel section cannot become an approach road");
        Check(KgAddressDiscovery.Assess([tourism,approach],"Trần Thánh Tông")=="photon_conflict","approach reference cannot vote away a different Photon address");
        Check(KgAddressDiscovery.Assess([approach],approach.Street)=="address_role_unconfirmed","approach-only evidence does not verify contact address");
        var legacy=JsonSerializer.SerializeToNode(tourism)!.AsObject();legacy.Remove("Role");legacy.Remove("PublisherGroup");legacy.Remove("RoleBasis");
        Check(legacy.Deserialize<AddressSourceFact>()!.Role=="unknown","historical facts without role stay unknown instead of receiving inferred roles");
        Check(AddressSourceClient.Allowed(approach.Url) && !AddressSourceClient.Allowed("https://phatgiao.org.vn/another.html"),"new source registry permits only its configured reference article");
        foreach(var url in new[]{"http://visitlamdong.vn/vi/abc","https://localhost/vi/abc","https://visitlamdong.vn.evil.test/vi/abc","https://visitlamdong.vn/vi/abc?redirect=1","https://giaophandalat.com/wp-admin/","https://visitlamdong.vn:444/vi/abc"})
            Check(!AddressSourceClient.Allowed(url),"blocked source URL: "+url);
        Check(AddressSourceClient.RobotsAllows("User-agent: *\nDisallow: /wp-admin/\nAllow: /wp-admin/public","/wp-admin/public"),"most specific robots rule is honored");
        Check(!AddressSourceClient.RobotsAllows("User-agent: *\nDisallow: /vi/","/vi/thienvientruclam"),"robots disallow blocks content reads");
        Check(!AddressSourceClient.RobotsAllows("User-agent: *\nAllow: /\nUser-agent: TravelPlannerKGBot\nDisallow: /","/vi/abc"),"bot-specific robots group takes precedence");
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:AddressDiscovery:Enabled","true"},{"KnowledgeGraph:Wikidata:UserAgent","TravelPlannerKGBot/0.2 (https://example.org/contact)"}}).Build();
        var handler=new Handler();using var http=new HttpClient(handler);var client=new AddressSourceClient(http,config);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach(var id in new[]{8,40})db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,Location=new(){LocationId=id,Name=id==8?"Thiền viện Trúc Lâm":"Nhà thờ Du Sinh",Latitude=11.94,Longitude=108.44},CityKey="dalat",Status="approved",IsActive=true});
        await db.SaveChangesAsync();var before=JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync());
        foreach(var e in await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).ToArrayAsync())
        {
            var target=new OsmSupplementTarget(e.Id,e.Revision,e.Location.Name,[],e.Kind,null,null,null,e.Location.Latitude,e.Location.Longitude,[]);
            var json=JsonSerializer.Serialize(new KgQualityTaskBody(KgPlaceQualityService.Rule,target,["missing_address"],["fetch_compare_photon"]));
            kg.PlaceQualityTasks.Add(new(){CatalogId=e.Id,CatalogRevision=e.Revision,ActorId=1,CreatedAt=DateTime.UtcNow,TaskKey=KgOntology.Hash("fixture-"+e.Id),PayloadJson=json,PayloadHash=KgOntology.Hash(json)});
        }
        await kg.SaveChangesAsync();
        var context=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"))}};
        var access=new CatalogAccess(context,config);var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(http,config),config);
        var staging=new KgSupplementStaging(kg,db,access,previews,config);var clock=new Clock();var service=new KgAddressDiscovery(db,kg,access,client,previews,staging,config,clock);
        await service.Run(new());
        Check(await kg.AddressDiscoveryRuns.CountAsync()==2 && (await kg.AddressDiscoveryRuns.SingleAsync(r=>r.CatalogId==40)).State=="source_conflict","pipeline discovers sources and records conflicts without manual URL entry");
        var calls=handler.Calls;await service.Run(new());
        Check(await kg.AddressDiscoveryRuns.CountAsync()==2 && calls==handler.Calls,"repeated run within five minutes reuses receipts without extra network calls");
        Check(before==JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync()),"source discovery never changes catalog/location values");
        var history=JsonSerializer.SerializeToElement(await service.History());
        Check(history.GetProperty("Items").EnumerateArray().All(i=>i.GetProperty("Readable").GetBoolean()),"editor can inspect current source facts and hashes");
        clock.Offset=TimeSpan.FromMinutes(6);await service.Run(new([8,40]));
        var latestView=JsonSerializer.SerializeToElement(await service.History());var allView=JsonSerializer.SerializeToElement(await service.History(history:true));
        Check(latestView.GetProperty("Total").GetInt32()==2 && latestView.GetProperty("TotalRuns").GetInt32()==4 && latestView.GetProperty("Items").GetArrayLength()==2,"default view selects one latest receipt per place before pagination");
        Check(allView.GetProperty("Total").GetInt32()==4 && allView.GetProperty("History").GetBoolean(),"explicit history keeps all receipts available");
        Check(latestView.GetProperty("Items").EnumerateArray().All(item=>item.GetProperty("Id").GetGuid()==allView.GetProperty("Items").EnumerateArray().First(r=>r.GetProperty("CatalogId").GetInt32()==item.GetProperty("CatalogId").GetInt32()).GetProperty("Id").GetGuid()),"latest view returns newest receipt instead of hiding old rows after pagination");
        var catalog=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==8);catalog.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();
        Check(JsonSerializer.SerializeToElement(await service.History()).GetProperty("Items").EnumerateArray().Single(i=>i.GetProperty("CatalogId").GetInt32()==8).GetProperty("Current").GetBoolean()==false,"catalog revision changes mark historical evidence as stale");
        clock.Offset=TimeSpan.FromDays(8);Check(JsonSerializer.SerializeToElement(await service.History()).GetProperty("Items").EnumerateArray().All(i=>i.GetProperty("Body").ValueKind==JsonValueKind.Null),"expired source facts are hidden without erasing history");clock.Offset=TimeSpan.Zero;
        config["KnowledgeGraph:AddressDiscovery:Enabled"]="false";calls=handler.Calls;
        await Reject<InvalidOperationException>(()=>service.Run(new()),"disabled discovery cannot fetch or write");
        Check(calls==handler.Calls && JsonSerializer.SerializeToElement(await service.History()).GetProperty("Items").EnumerateArray().All(i=>!i.GetProperty("Readable").GetBoolean()),"disabled source hides stored facts and leaves metadata");config["KnowledgeGraph:AddressDiscovery:Enabled"]="true";
        await Reject<ArgumentException>(()=>service.Run(new([19])),"missing or unapproved catalog IDs cannot trigger a crawl");
        context.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Tests"));
        await Reject<UnauthorizedAccessException>(()=>service.Run(new()),"ordinary user cannot trigger source discovery");
        await Reject<UnauthorizedAccessException>(()=>service.History(),"ordinary user cannot read internal discovery evidence");
        context.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"));
        var receipt=await kg.AddressDiscoveryRuns.FirstAsync();receipt.State="source_unavailable";
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"source discovery receipts are immutable");kg.ChangeTracker.Clear();
        using var deniedHttp=new HttpClient(new Handler{Robots="User-agent: *\nDisallow: /"});
        Check((await new AddressSourceClient(deniedHttp,config).Fetch(tourism.Url,default)).Error=="robots_disallowed","client enforces robots before reading the source page");
    }
}
