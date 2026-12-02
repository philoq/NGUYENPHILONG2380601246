using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class OsmSupplementChecks
{
    static readonly DateTimeOffset Now=DateTimeOffset.Parse("2040-01-01T00:00:00Z");
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static async Task Reject<T>(Func<Task> action,string message)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+message);return;}throw new Exception(message);}
    static Dictionary<string,object?> Element(long id=1,string name="Dinh I",string type="node",string house="3/9",string kind="attraction",double lat=11.94,string? qid="Q1")=>new(){
        ["type"]=type,["id"]=id,["version"]=3,["timestamp"]="2039-12-31T00:00:00Z",["lat"]=lat,["lon"]=108.44,["center"]=new{lat,lon=108.44},
        ["tags"]=new Dictionary<string,string?>{{"name",name},{"tourism",kind},{"addr:housenumber",house},{"addr:street","Đường 3/4"},{"wikidata",qid}}.Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>p.Value)};
    static string Body(params object[] elements)=>JsonSerializer.Serialize(new{osm3s=new{timestamp_osm_base="2039-12-31T00:00:00Z"},elements});
    public static async Task Run()
    {
        var target=new OsmSupplementTarget(1,"revision","Dinh 1",[],"attraction","3/9","Đường 3/4",null,11.94,108.44,["Q1"]);
        OsmSupplementComparison Compare(params object[] e)=>OsmSupplementMatcher.Compare(target,OsmSupplementParser.Parse(Body(e),Now));
        Check(Compare(Element()).State=="review_candidate","Dinh I and Dinh 1 match only as review candidates, never publication");
        Check(Compare(Element(name:"Dinh II")).State=="identity_conflict","QID alone cannot override a Dinh I/II mismatch");
        Check(Compare(Element(qid:"Q2")).Matches.Single().Issues.Contains("wikidata_identity_conflict"),"contradictory Wikidata IDs remain held");
        Check(Compare(Element(house:"39")).Matches.Single().Issues.Contains("house_number_conflict"),"house-number slash is preserved and not merged with 39");
        var wrongStreet=Element();((Dictionary<string,string?>)wrongStreet["tags"]!)["addr:street"]="Đường 34";
        Check(Compare(wrongStreet).Matches.Single().Issues.Contains("street_conflict"),"street-name slash is preserved instead of merging 3/4 with 34");
        Check(Compare(Element(kind:"hotel")).State=="identity_conflict","same name across place kinds is not identity proof");
        Check(Compare(Element(lat:11.95)).State=="identity_conflict","large representative-coordinate displacement requires review");
        Check(Compare(Element(),Element(2,type:"way")).State=="ambiguous","same-name node and way remain separate candidates");
        Check(Compare(Element(type:"way")).Matches.Single().Source.PositionRole=="bounding_box_center","area center is never promoted to an entrance");
        var sparse=Element();var sparseTags=(Dictionary<string,string?>)sparse["tags"]!;sparseTags.Remove("addr:housenumber");sparseTags.Remove("addr:street");
        var sparseRow=Compare(sparse).Matches.Single();Check(sparseRow.Issues.Contains("structured_address_incomplete") && sparseRow.Source.HouseNumber==null && sparseRow.Source.Address==null,"missing address fields stay unknown without reverse-geocoding guesses");
        Check(Compare(Element(name:"Other name",qid:"Q2")).State=="not_found","not-found is distinct from provider failure");
        Check(OsmSupplementMatcher.Compare(target with{Latitude=null},OsmSupplementParser.Parse(Body(Element()),Now)).State=="missing_anchor","missing anchor is not replaced by an AI coordinate");
        Check(OsmSupplementMatcher.Compare(target with{Latitude=10},OsmSupplementParser.Parse(Body(Element()),Now)).State=="out_of_scope","catalog anchor outside Dalat is held");
        var facts=Compare(Element()).Matches.Single().Source.Facts;Check(facts.Any(f=>f.Field=="addr:housenumber" && f.Value=="3/9" && f.Locator.Contains("addr:housenumber")) && facts.All(f=>f.Field!="price"),"field locators and source values survive; prices are never invented");
        await Reject<InvalidDataException>(()=>Task.FromResult(OsmSupplementParser.Parse(Body(Element()).Replace("\"elements\":","\"remark\":\"timeout\",\"elements\":"),Now)),"Overpass partial/remark responses are rejected");
        await Reject<InvalidDataException>(()=>Task.FromResult(OsmSupplementParser.Parse(Body(Enumerable.Range(1,201).Select(i=>(object)Element(i)).ToArray()),Now)),"over-limit responses cannot silently discard candidates");
        await Reject<InvalidDataException>(()=>Task.FromResult(OsmSupplementParser.Parse(Body(Element(),Element()),Now)),"duplicate source object IDs reject the response");
        await Reject<InvalidDataException>(()=>Task.FromResult(OsmSupplementParser.Parse(Body(Element()).Replace("\"id\":1,","\"id\":1,\"id\":2,"),Now)),"duplicate JSON keys cannot change source identity");
        var future=Element();future["timestamp"]="2050-01-01T00:00:00Z";
        await Reject<InvalidDataException>(()=>Task.FromResult(OsmSupplementParser.Parse(Body(future),Now)),"future source timestamps do not count as current evidence");
        Check(!OsmSupplementClient.Query(11.94,108.44).Contains("Dinh") && OsmSupplementClient.Query(11.94,108.44).Contains("201"),"query accepts only bounded numeric catalog anchors, not arbitrary names or SPARQL");
        var clock=new Clock();var settings=new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:SupplementalOsm:Enabled","true"},{"KnowledgeGraph:SupplementalOsm:UserAgent","TravelPlannerTest/1.0 (https://example.org/contact)"}};
        var config=new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var handler=new Handler();var network=new OsmSupplementClient(new HttpClient(handler),config,clock);
        var fetched=await network.Fetch(11.94,108.44,default);Check(fetched.Body!=null && handler.LastUrl==OsmSupplementClient.Endpoint && handler.Calls==1,"live adapter uses a single fixed POST endpoint and bounded successful response");
        clock.Now=clock.Now.AddMinutes(1);handler.Status=429;var limited=await network.Fetch(11.94,108.44,default);var held=await network.Fetch(11.94,108.44,default);
        Check(limited.ErrorCode=="source_rate_limited" && held.ErrorCode=="local_backoff" && handler.Calls==2,"429 applies backoff without automatic retry loops");
        clock.Now=clock.Now.AddHours(1);handler.Status=302;Check((await network.Fetch(11.94,108.44,default)).ErrorCode=="source_http_error","redirect responses are not treated as source data");
        clock.Now=clock.Now.AddMinutes(1);handler.Status=200;handler.Large=true;Check((await network.Fetch(11.94,108.44,default)).ErrorCode=="source_body_too_large","decompressed source payload is size-bounded");handler.Large=false;
        var disabled=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:SupplementalOsm:Enabled","false"}}).Build();var calls=handler.Calls;
        foreach(var invalid in new[]{"https://localhost/api/interpreter","https://overpass-api.de.evil.test/api/interpreter","https://overpass-api.de/api/interpreter?redirect=1","http://overpass-api.de/api/interpreter"})
        {
            var bad=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:SupplementalOsm:Endpoint",invalid}}).Build();
            await Reject<ArgumentException>(()=>Task.FromResult(OsmSupplementClient.SelectedEndpoint(bad)),"unapproved endpoint is rejected: "+invalid);
        }
        clock.Now=clock.Now.AddHours(1);var alternative=new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:SupplementalOsm:Endpoint",OsmSupplementClient.AlternateEndpoint}}).Build();
        await new OsmSupplementClient(new HttpClient(handler),alternative,clock).Fetch(11.94,108.44,default);
        Check(handler.LastUrl==OsmSupplementClient.AlternateEndpoint,"approved alternate is selected explicitly without automatic failover");calls=handler.Calls;
        Check((await new OsmSupplementClient(new HttpClient(handler),disabled,clock).Fetch(11.94,108.44,default)).ErrorCode=="source_disabled" && calls==handler.Calls,"disabled adapter does not contact provider");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};var access=new CatalogAccess(http,config);
        for(var i=1;i<=22;i++)db.LocationCatalogEntries.Add(new(){Id=i,LocationId=i,Location=new(){LocationId=i,Name="Dinh I",Latitude=11.94,Longitude=108.44},Kind="attraction",CityKey="dalat",Status=i==22?"pending":"approved",IsActive=true});await db.SaveChangesAsync();
        clock.Now=clock.Now.AddHours(1);var service=new KgOsmSupplement(db,kg,access,network,config);
        var page=JsonSerializer.SerializeToElement(await service.Targets());Check(page.GetProperty("Items").GetArrayLength()==20 && page.GetProperty("HasNext").GetBoolean() && JsonSerializer.SerializeToElement(await service.Targets(20)).GetProperty("Items").GetArrayLength()==1,"approved targets paginate without leaking pending catalog items");
        var report=await service.Preview(1);Check(!report.Persisted && !report.Published && report.LicenseUrl==KgOsmSupplement.LicenseUrl && report.DocumentHash!=null && !await kg.DocumentVersions.AnyAsync() && !await db.LocationCatalogAudits.AnyAsync(),"preview returns attribution/hash but cannot write KG or catalog");
        await Reject<KeyNotFoundException>(()=>service.Preview(22),"pending catalog cannot trigger a source lookup");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>service.Preview(1),"ordinary user cannot trigger supplemental lookup");
    }
    sealed class Clock:TimeProvider{public DateTimeOffset Now=OsmSupplementChecks.Now;public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Handler:HttpMessageHandler
    {
        public int Status=200,Calls;public bool Large;public string? LastUrl;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){Calls++;LastUrl=request.RequestUri!.AbsoluteUri;var response=new HttpResponseMessage((HttpStatusCode)Status){Content=new StringContent(Large?new string('x',OsmSupplementClient.MaxBytes+1):Body(Element()))};if(Status==429)response.Headers.RetryAfter=new(TimeSpan.FromSeconds(30));return Task.FromResult(response);}
    }
}
