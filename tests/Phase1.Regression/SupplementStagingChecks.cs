using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SupplementStagingChecks
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static async Task Reject<T>(Func<Task> action,string message)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+message);return;}throw new Exception(message);}
    internal static string Fixture(string name="Bến Xe Liên Tỉnh",int count=1)=>JsonSerializer.Serialize(new{type="FeatureCollection",features=Enumerable.Range(1,count).Select(i=>new{type="Feature",properties=new{osm_type="N",osm_id=990000000L+i,name,housenumber="01",street="Tô Hiến Thành",osm_key="amenity",osm_value="bus_station"},geometry=new{type="Point",coordinates=new[]{108.4455138,11.9268818}}})});
    internal sealed class Handler(string body):HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});}
    public static async Task Run()
    {
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:Wikidata:UserAgent","TravelPlannerTests/1.0 (https://example.org/contact)"}}).Build();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};var access=new CatalogAccess(http,config);var clock=new Clock();
        var entry=new LocationCatalogEntry{Id=34,LocationId=34,Location=new(){LocationId=34,Name="Bến Xe Liên Tỉnh",Address="01 Tô Hiến Thành",Latitude=11.9268818,Longitude=108.4455138},HouseNumber="01",Street="Tô Hiến Thành",Kind="transport",CityKey="dalat",Status="approved",IsActive=true};db.LocationCatalogEntries.Add(entry);await db.SaveChangesAsync();
        var source=new KgSource{SourceKey=KgPhotonPolicy.SourceKey};var policy=new KgSourcePolicy{SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.AddDays(-1).UtcDateTime};kg.AddRange(source,policy);await kg.SaveChangesAsync();
        var provider=new PhotonProvider(new PhotonClient(new HttpClient(new Handler(Fixture())),config,clock),config);var old=new OsmSupplementClient(new HttpClient(new Handler("{}")),config);
        var previews=new KgOsmSupplement(db,kg,access,old,config,[provider]);var staging=new KgSupplementStaging(kg,db,access,previews,config,clock);var preview=await previews.Preview(34,provider:"photon");
        Check(PhotonClient.IsAllowedSnapshotUrl(PhotonClient.QueryUrl(preview.Target)),"only canonical bounded Photon URLs qualify for source snapshots");
        var request=new KgSupplementStageRequest(34,preview.Token);var saved=JsonSerializer.SerializeToElement(await staging.Stage(request));var repeated=JsonSerializer.SerializeToElement(await staging.Stage(request));
        Check(saved.GetProperty("Id").GetGuid()==repeated.GetProperty("Id").GetGuid() && await kg.SupplementRuns.CountAsync()==1 && await kg.DocumentVersions.CountAsync()==1 && await kg.SupplementProposals.CountAsync()==1,"same preview stores one immutable snapshot/run/proposal across retries");
        var version=await kg.DocumentVersions.AsNoTracking().SingleAsync();Check(version.CaptureKind=="photon_geojson" && version.ContentHash==KgOntology.Hash(version.ContentJson!) && version.RetentionDeadline==version.FetchedAt!.Value.AddDays(7) && version.LegacyReviewedOn==null,"raw source has validated hash, actual fetch time and explicit internal seven-day deadline");
        var proposal=await kg.SupplementProposals.AsNoTracking().SingleAsync();var body=JsonSerializer.Deserialize<KgSupplementProposalBody>(proposal.PayloadJson)!;
        Check(proposal.State=="pending_review" && body.Candidate.Source.Revision==null && body.Candidate.Source.EditedAt==null && body.Changes.All(c=>c.Locator!=null),"staging keeps unknown revision/edit time, source locators and pending data-review state");
        Check(!await kg.Assertions.AnyAsync() && !await kg.Entities.AnyAsync() && !await db.LocationCatalogAudits.AnyAsync() && (await db.LocationCatalogEntries.SingleAsync()).Status=="approved","snapshot/staging cannot publish KG facts or change catalog approval");
        var runId=saved.GetProperty("Id").GetGuid();Check(saved.GetProperty("Readable").GetBoolean() && saved.GetProperty("Persisted").GetBoolean() && !saved.GetProperty("Published").GetBoolean(),"saved report is explicitly persisted and readable by editor but never published");
        kg.ChangeTracker.Clear();var rewrite=await kg.SupplementProposals.SingleAsync();rewrite.State="held_conflict";await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"proposal history cannot be rewritten");kg.ChangeTracker.Clear();
        entry.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();await Reject<DbUpdateConcurrencyException>(()=>staging.Stage(request),"catalog revision changes reject a stale preview without creating another source record");
        var fresh=await previews.Preview(34,provider:"photon");entry.IsActive=false;await db.SaveChangesAsync();await Reject<KeyNotFoundException>(()=>staging.Stage(new(34,fresh.Token)),"archived catalog entries cannot create new staging");entry.IsActive=true;await db.SaveChangesAsync();
        var nowPolicy=await previews.Preview(34,provider:"photon");kg.Policies.Add(new(){SourceId=source.Id,Version="revoked-v2",Status="revoked",RecordedAt=clock.Now.UtcDateTime});await kg.SaveChangesAsync();
        await Reject<InvalidOperationException>(()=>staging.Stage(new(34,nowPolicy.Token)),"revoked latest policy blocks source storage");
        var hidden=JsonSerializer.SerializeToElement(await staging.Read(runId));Check(!hidden.GetProperty("Readable").GetBoolean() && hidden.GetProperty("Report").ValueKind==JsonValueKind.Null && hidden.GetProperty("Proposals").GetArrayLength()==0,"policy revocation hides stored preview and derivative proposal content");
        clock.Now=clock.Now.AddDays(8);var expired=JsonSerializer.SerializeToElement(await staging.Read(runId));Check(!expired.GetProperty("Readable").GetBoolean() && expired.GetProperty("Proposals").GetArrayLength()==0,"expired source cannot be replayed through staging history");
        var retention=await new KgRetention(kg,db,access,clock).Preview();Check(retention.Items.Single(i=>i.VersionId==version.Id).References.SupplementRuns==1 && retention.Items.Single(i=>i.VersionId==version.Id).Action=="review_preserve_lineage","retention counts staging references and protects their source lineage");
        Check(await kg.SupplementRuns.CountAsync()==1 && await kg.DocumentVersions.CountAsync()==1,"rejected operations and expired reads add no duplicate source or staging rows");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>staging.Stage(request),"ordinary account cannot store source snapshots");await Reject<UnauthorizedAccessException>(()=>staging.Read(runId),"ordinary account cannot read staging source content");
    }
    sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
}
