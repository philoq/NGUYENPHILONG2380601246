using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PhotonProviderChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> action,string text)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    static object Feature(long id=1,string name="Dinh I",string type="N",string house="3/9",string street="Đường 3/4",string kind="attraction",double lat=11.94)=>new{type="Feature",properties=new{osm_type=type,osm_id=id,name,housenumber=house,street,osm_key="tourism",osm_value=kind},geometry=new{type="Point",coordinates=new[]{108.44,lat}}};
    static string Body(params object[] rows)=>JsonSerializer.Serialize(new{type="FeatureCollection",features=rows});
    public static async Task Run()
    {
        var target=new OsmSupplementTarget(1,"catalog-revision","Dinh 1",[],"attraction","3/9","Đường 3/4",null,11.94,108.44,[]);
        var parsed=PhotonParser.Parse(Body(Feature()));var row=parsed.Elements.Single();
        Check(row.Revision==null && row.EditedAt==null && parsed.BaseTimestamp==null,"Photon never invents original revision, edit time or index timestamp");
        Check(row.AddressBasis=="geocoder_properties" && row.Facts.Any(f=>f.Field=="photon.street" && f.Locator=="$.features[0].properties.street") && row.Facts.All(f=>!f.Field.StartsWith("addr:")),"geocoder fields retain their own names and exact response locators");
        Check(row.PositionRole=="photon_representative_point" && row.Address==null && row.WikidataId==null,"provider point is not an entrance and missing full address/QID remain unknown");
        Check(OsmSupplementMatcher.Compare(target,parsed).State=="review_candidate","Photon reuses ordinal-safe identity matcher without automatic approval");
        Check(OsmSupplementMatcher.Compare(target,PhotonParser.Parse(Body(Feature(name:"Dinh II")))).State=="not_found","Dinh II never becomes Dinh I through source search");
        Check(OsmSupplementMatcher.Compare(target,PhotonParser.Parse(Body(Feature(house:"39")))).State=="identity_conflict","Photon house slash conflict remains held");
        Check(OsmSupplementMatcher.Compare(target,PhotonParser.Parse(Body(Feature(street:"Đường 34")))).State=="identity_conflict","Photon street slash conflict remains held");
        var textual=OsmSupplementMatcher.Compare(target with{Street=null,Address="02, Trần Phú, Đà Lạt"},PhotonParser.Parse(Body(Feature(street:"Hồ Tùng Mậu"))));
        Check(textual.State=="identity_conflict" && textual.Matches.Single().Issues.Contains("unstructured_address_difference_requires_review"),"unstructured catalog address still surfaces a different geocoder street without rewriting it");
        Check(OsmSupplementMatcher.Compare(target,PhotonParser.Parse(Body(Feature(),Feature(2,type:"R")))).State=="ambiguous","same-name Photon node/relation are not silently merged");
        Check(OsmSupplementMatcher.Compare(target,PhotonParser.Parse(Body(Feature(kind:"hotel")))).State=="identity_conflict","different place kind cannot become an identity match");
        await Reject<InvalidDataException>(()=>Task.FromResult(PhotonParser.Parse(Body(Feature(),Feature()))),"duplicate Photon identities are rejected");
        await Reject<InvalidDataException>(()=>Task.FromResult(PhotonParser.Parse(Body(Feature(type:"W/../../")))),"invalid OSM type cannot create source URLs");
        await Reject<InvalidDataException>(()=>Task.FromResult(PhotonParser.Parse(Body(Feature(lat:10)))),"out-of-scope provider point is rejected");
        var capped=PhotonParser.Parse(Body(Enumerable.Range(1,11).Select(i=>Feature(i)).ToArray()));
        Check(capped.LimitReached && capped.Elements.Length==11,"search sentinel preserves bounded candidates while marking possible truncation");
        await Reject<InvalidDataException>(()=>Task.FromResult(PhotonParser.Parse(Body(Enumerable.Range(1,12).Select(i=>Feature(i)).ToArray()))),"responses beyond the sentinel cap are rejected");
        await Reject<InvalidDataException>(()=>Task.FromResult(PhotonParser.Parse(Body(Feature()).Replace("\"osm_id\":1,","\"osm_id\":1,\"osm_id\":2,"))),"duplicate JSON properties are rejected");
        var url=PhotonClient.QueryUrl(target with{Name="Bến xe liên tỉnh Đà Lạt — 01 Tô Hiến Thành"});Check(url.StartsWith(PhotonClient.Endpoint+"?q=") && !Uri.UnescapeDataString(url).Contains("—") && url.Contains("limit=11") && url.Contains("bbox="),"one encoded fixed-host search uses catalog place name and bounded pilot region");
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:Wikidata:UserAgent","TravelPlannerTests/1.0 (https://example.org/contact)"}}).Build();
        var clock=new Clock();var handler=new Handler{Body=Body(Feature())};var client=new PhotonClient(new HttpClient(handler),config,clock);var provider=new PhotonProvider(client,config);
        var first=await provider.FetchAsync(target,default);clock.Now=clock.Now.AddSeconds(1);var cached=await provider.FetchAsync(target,default);
        Check(first.Parsed!=null && !first.FromCache && cached.FromCache && handler.Calls==1 && first.Fetch.FetchedAt==cached.Fetch.FetchedAt,"validated cache avoids duplicate network calls and preserves original fetch time");
        Check(provider.Describe().SourceKey!="osm:overpass:odbl" && provider.Describe().Provider=="photon","Photon keeps separate source identity from Overpass");
        clock.Now=clock.Now.AddMinutes(6);var renewed=await provider.FetchAsync(target,default);Check(!renewed.FromCache && handler.Calls==2 && renewed.Fetch.FetchedAt>first.Fetch.FetchedAt,"cache expires after five minutes rather than refreshing itself on hits");
        clock.Now=clock.Now.AddMinutes(1);handler.Status=429;var other=target with{Name="rate limit fixture"};var limited=await provider.FetchAsync(other,default);var calls=handler.Calls;var held=await provider.FetchAsync(other,default);
        Check(limited.Fetch.ErrorCode=="source_rate_limited" && held.Fetch.ErrorCode=="local_backoff" && handler.Calls==calls,"429 responses apply backoff without retry storms or successful caching");
        clock.Now=clock.Now.AddMinutes(2);handler.Status=200;handler.Body="{}";var invalid=await provider.FetchAsync(other,default);clock.Now=clock.Now.AddSeconds(4);var invalidAgain=await provider.FetchAsync(other,default);
        Check(invalid.Parsed==null && invalidAgain.Parsed==null && !invalidAgain.FromCache,"malformed HTTP 200 source bodies never enter the valid cache");
        clock.Now=clock.Now.AddMinutes(1);handler.Body=new string('x',PhotonClient.MaxBytes+1);Check((await provider.FetchAsync(other,default)).Fetch.ErrorCode=="source_body_too_large","Photon response bytes are bounded");
        clock.Now=clock.Now.AddMinutes(1);handler.Status=302;Check((await provider.FetchAsync(other,default)).Fetch.ErrorCode=="source_http_error","redirect responses are not accepted as Photon data");
        var disabled=new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:SupplementalPhoton:Enabled","false"}}).Build();calls=handler.Calls;
        Check((await new PhotonClient(new HttpClient(handler),disabled,clock).Fetch(target,default)).Fetch.ErrorCode=="source_disabled" && handler.Calls==calls,"source disable also blocks cached data and sends no network request");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.LocationCatalogEntries.Add(new(){Id=1,LocationId=1,Location=new(){LocationId=1,Name="Dinh 1",Latitude=11.94,Longitude=108.44},Kind="attraction",CityKey="dalat",Status="approved",IsActive=true});await db.SaveChangesAsync();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};var access=new CatalogAccess(http,config);
        var old=new OsmSupplementClient(new HttpClient(new Handler()),config);var service=new KgOsmSupplement(db,kg,access,old,config,[provider]);
        clock.Now=clock.Now.AddMinutes(10);handler.Status=200;handler.Body=Body(Feature());
        var report=await service.Preview(1,provider:"photon");
        Check(report.Provider=="photon" && report.DocumentHash!=null && report.BaseTimestamp==null && report.Comparison.Issues.Contains("source_revision_unknown") && !report.Published && !report.Persisted,"provider-aware preview keeps source metadata and unknowns without publication");
        Check(!await kg.DocumentVersions.AnyAsync() && !await kg.Assertions.AnyAsync() && !await db.LocationCatalogAudits.AnyAsync() && (await db.LocationCatalogEntries.SingleAsync()).Status=="approved","preview does not change KG, catalog or audits");
        await Reject<ArgumentException>(()=>service.Preview(1,provider:"https://evil.test"),"request cannot select an arbitrary provider URL");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>service.Preview(1,provider:"photon"),"ordinary accounts cannot trigger Photon provider lookups");
    }
    sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.Parse("2041-01-01T00:00:00Z");public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Handler:HttpMessageHandler{public int Calls,Status=200;public string Body="{}";protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){Calls++;return Task.FromResult(new HttpResponseMessage((HttpStatusCode)Status){Content=new StringContent(Body)});}}
}
