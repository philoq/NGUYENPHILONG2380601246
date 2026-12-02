using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRoutingChecks
{
    private sealed class HttpFixtureFactory:HttpMessageHandler,IHttpClientFactory
    {
        public bool RequireAgent=true; public bool NoSegment;
        public HttpClient CreateClient(string name)=>new(this,false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var agentOk=request.Headers.UserAgent.Any();
            var status=RequireAgent && !agentOk?System.Net.HttpStatusCode.Forbidden:NoSegment?System.Net.HttpStatusCode.BadRequest:System.Net.HttpStatusCode.OK;
            var json=status==System.Net.HttpStatusCode.Forbidden?"<html>Forbidden</html>":NoSegment?"{\"code\":\"NoSegment\"}":
                "{\"code\":\"Ok\",\"routes\":[{\"duration\":600,\"distance\":5000}],\"waypoints\":[{\"distance\":2,\"location\":[108.4,11.9]},{\"distance\":3,\"location\":[108.4,11.92]}]}";
            return Task.FromResult(new HttpResponseMessage(status) { Content=new StringContent(json) });
        }
    }
    private sealed class Provider:IKgRouteProvider
    {
        public string Identity=>"https://example.org/osrm"; public string Profile=>"osrm-driving:fixture"; public string Mode=>"car";
        public int Calls; public string Status="routed";
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct)
        { Calls++; return Task.FromResult(Status=="routed"?new KgRouteObservation(Status,DateTimeOffset.UtcNow,5000,600,2,3):new(Status,DateTimeOffset.UtcNow,Reason:Status)); }
    }
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default);
        var roots=new[]{new KgEntity { TypeCode="Place",ContractVersion="1.0.0",Visibility="public" },new KgEntity { TypeCode="Place",ContractVersion="1.0.0",Visibility="public" }};
        for(var i=0;i<2;i++)
        {
            kg.AddRange(roots[i],new KgPlace { EntityId=roots[i].Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=roots[i].Id,LegacyTable="LocationCatalogEntries",LegacyId=950001+i });
            legacy.Locations.Add(new Location { LocationId=950001+i,Name="Routing fixture "+i,Address="Synthetic" });
            legacy.LocationCatalogEntries.Add(new() { Id=950001+i,LocationId=950001+i,Status="approved",IsActive=true,Revision="fixture" });
        }
        await kg.SaveChangesAsync(); await legacy.SaveChangesAsync();
        var review=new KgAccessReview(kg,legacy,access); var provider=new Provider(); var service=new KgRouting(kg,review,new KgOperatingEvidence(kg),access,provider);
        var now=DateTimeOffset.UtcNow;
        var d=new KgAccessDraft(roots[0].Id,"gate","Fixture access","dropoff","car","documented",11.9,108.4,"dropoff","unrestricted",null,5,
            "https://example.org/access",now.AddMinutes(-1),"Synthetic access proof",now.AddDays(-1),now.AddDays(2));
        var req=new KgRouteRequest(roots[0].Id,roots[1].Id,now);
        Check((await service.Inspect(req,default)).Status=="unknown" && provider.Calls==0,"no coordinates-to-route shortcut");
        await Reject<ArgumentException>(()=>review.Submit(d with { Latitude=108.4,Longitude=11.9 },default),"lat/lon reversal blocked");
        var first=await review.Submit(d,default); var count=await kg.Assertions.CountAsync();
        Check((await review.Submit(d,default)).VersionId==first.VersionId && await kg.Assertions.CountAsync()==count,"access intake idempotent");
        Check((await service.Inspect(req,default)).Status=="unknown" && provider.Calls==0,"pending endpoint not used");
        await Reject<DbUpdateConcurrencyException>(()=>review.Review(new(first.VersionId,"old","approve","Fixture"),default),"stale review blocked");
        await review.Review(new(first.VersionId,first.Revision,"approve","Fixture evidence"),default);
        var second=await review.Submit(d with { EntityId=roots[1].Id,Latitude=11.92,WalkMinutes=8 },default);
        await review.Review(new(second.VersionId,second.Revision,"approve","Fixture evidence"),default);
        var routed=await service.Inspect(req,default);
        Check(routed.Status=="valid" && routed.DrivingMinutes==10 && routed.WalkingMinutes==13 && routed.BufferMinutes==13 && routed.TotalMinutes==36,"separate driving, walking, buffer without double count");
        Check(routed.Observation!.DataVersion==null && routed.Limitations!.Contains("provider_data_age_not_verified"),"missing dataset version not invented");
        var cached=await service.Inspect(req,default);
        Check(cached.CacheHit && provider.Calls==1 && cached.Observation!.CheckedAt==routed.Observation.CheckedAt,"cache keeps original checked time");
        Check((await service.Inspect(req with { FromEntityId=roots[1].Id,ToEntityId=roots[0].Id },default)).Status=="valid" && provider.Calls==2,"directional cache A-B differs B-A");
        Check((await service.Inspect(req with { Mode="motorbike" },default)).Status=="unknown" && provider.Calls==2,"car not reused for motorbike");
        var changed=await review.Submit(d with { Latitude=11.901,WalkMinutes=7,Note="New synthetic position" },default);
        await review.Review(new(changed.VersionId,changed.Revision,"approve","New evidence"),default);
        var refreshed=await service.Inspect(req,default);
        Check(!refreshed.CacheHit && provider.Calls==3 && refreshed.RouteEntityId!=routed.RouteEntityId,"new point version invalidates cache, old route remains");
        Check(await kg.RouteEstimates.AnyAsync(r=>r.EntityId==routed.RouteEntityId),"route history retained");
        var lastMile=await review.Submit(d with { WalkMinutes=null,Note="Synthetic last mile missing" },default);
        await review.Review(new(lastMile.VersionId,lastMile.Revision,"approve","Record unknown last mile"),default);
        Check((await service.Inspect(req,default)).Status=="unknown" && provider.Calls==3,"missing walking leg cannot become zero");
        var viewpoint=await review.Submit(d with { Latitude=11.902,PositionRole="viewpoint",Note="Synthetic viewpoint" },default);
        await review.Review(new(viewpoint.VersionId,viewpoint.Revision,"approve","Keep source scope"),default);
        Check((await service.Inspect(req,default)).Status=="unknown" && provider.Calls==3,"viewpoint cannot become car gate by approval");
        var restored=await review.Submit(d with { Note="New synthetic check after viewpoint" },default);
        await review.Review(new(restored.VersionId,restored.Revision,"approve","Restore sourced access"),default);
        provider.Status="no_route";
        var noRoute=await service.Inspect(req,default);
        Check(noRoute.Status=="unknown" && noRoute.TotalMinutes==null && noRoute.Observation!.Status=="no_route","no route not zero minutes");
        var conflict=await review.Submit(d with { SourceUrl="https://example.org/other",Latitude=11.903 },default);
        await review.Review(new(conflict.VersionId,conflict.Revision,"approve","Independent source"),default);
        Check((await service.Inspect(req,default)).Status=="unknown","multiple eligible candidates require resolution");
        var candidates=await service.Candidates(roots[0].Id,"car",now,true,default);
        Check(candidates.All(c=>c.Reasons.Contains("source_conflict")),"competing sources explicitly flagged");
        Check((await service.Inspect(req with { FromAccessPointId=candidates[0].AccessPointId },default)).Status=="unknown","explicit selection cannot bypass conflicting source");
        var denied=await review.Submit(d with { ConditionState="not_allowed",Note="Synthetic restriction" },default);
        await review.Review(new(denied.VersionId,denied.Revision,"approve","Keep negative evidence"),default);
        var expired=await review.Submit(d with { EntityId=roots[1].Id,ValidTo=now.AddHours(-1),Note="Expired synthetic source",ValidFrom=now.AddDays(-2) },default);
        await review.Review(new(expired.VersionId,expired.Revision,"approve","Record expired evidence only"),default);
        Check((await service.Candidates(roots[1].Id,"car",now,false,default)).All(c=>c.Status!="valid" && c.Reasons.Contains("outside_validity")),"expired endpoint cannot reuse cached route");
        var parsedFrom=new KgAccessEndpoint("valid",Array.Empty<string>(),roots[0].Id,Latitude:11.9,Longitude:108.4);
        var parsedTo=parsedFrom with { Latitude=11.92 };
        using var good=JsonDocument.Parse("{\"code\":\"Ok\",\"routes\":[{\"duration\":600,\"distance\":5000}],\"waypoints\":[{\"distance\":2,\"location\":[108.4,11.9]},{\"distance\":3,\"location\":[108.4,11.92]}]}");
        Check(KgOsrmProvider.Parse(good.RootElement,parsedFrom,parsedTo,now).Status=="routed","OSRM lon/lat response parsed");
        using var swapped=JsonDocument.Parse(good.RootElement.GetRawText().Replace("108.4,11.9","11.9,108.4"));
        Check(KgOsrmProvider.Parse(swapped.RootElement,parsedFrom,parsedTo,now).Status=="unknown","false snap metrics cannot hide wrong waypoint");
        using var httpFixture=new HttpFixtureFactory();
        var httpProvider=new KgOsrmProvider(httpFixture,new ConfigurationBuilder().Build());
        Check((await httpProvider.Fetch(parsedFrom,parsedTo,default)).Status=="routed","HTTP route works with server requiring application identification");
        httpFixture.NoSegment=true;
        Check((await httpProvider.Fetch(parsedFrom,parsedTo,default)).Status=="no_route","HTTP 400 NoSegment remains a structured route failure");
        var sourceData=KgAccessSourcePilot.Load(); KgAccessSourcePilot.Validate(sourceData);
        Check(sourceData.Items.All(i=>!i.Proof.BindingVerified && i.Draft.Mode=="unknown" && i.Draft.WalkMinutes==null && i.Draft.ValidTo==null),"source observations never infer car rights, walking duration or validity");
        var sourcePilot=new KgAccessSourcePilot(kg,legacy,review,access,provider);
        var beforeSource=await kg.Assertions.CountAsync();
        await Reject<ArgumentException>(()=>sourcePilot.Run(false,default),"missing canonical binding fails before writes");
        Check(beforeSource==await kg.Assertions.CountAsync(),"source preview is read only");
        foreach(var item in sourceData.Items)
        {
            var root=new KgEntity { TypeCode="Place",ContractVersion="1.0.0",Visibility="public" };
            kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=item.CatalogId });
            legacy.Locations.Add(new Location { LocationId=item.CatalogId,Name=item.Name,Address="Synthetic source mapping" });
            legacy.LocationCatalogEntries.Add(new() { Id=item.CatalogId,LocationId=item.CatalogId,Status="approved",IsActive=true,Revision="source-fixture" });
        }
        await kg.SaveChangesAsync(); await legacy.SaveChangesAsync();
        var sourcePreview=await sourcePilot.Run(false,default);
        var identity=await legacy.LocationCatalogEntries.SingleAsync(e=>e.Id==7); identity.Revision="identity-changed"; await legacy.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>sourcePilot.Run(true,default,sourcePreview.PreviewHash),"stale source intake hash blocked");
        identity.Revision="source-fixture"; await legacy.SaveChangesAsync();
        var importedSource=await sourcePilot.Run(true,default,sourcePreview.PreviewHash);
        Check(importedSource.Items.Length==3 && importedSource.Items.All(r=>r.State=="pending") && importedSource.ReadyForRouting==0,"source pilot only submits pending observations");
        var importedCount=await kg.Assertions.CountAsync(); var repeatedSource=await sourcePilot.Run(true,default,sourcePreview.PreviewHash);
        Check(importedSource.Items.Select(i=>i.VersionId).SequenceEqual(repeatedSource.Items.Select(i=>i.VersionId)) && importedCount==await kg.Assertions.CountAsync(),"source pilot repeats without duplicates");
        provider.Status="routed"; var probeCount=provider.Calls;
        var probes=await sourcePilot.Probe(default);
        Check(probes.Length==6 && provider.Calls==probeCount+6 && probes.All(p=>p.Status=="unknown" && !p.CanUseForPlanning && p.Observation!.Status=="routed") && importedCount==await kg.Assertions.CountAsync(),"successful geometry probes do not approve access or write KG route facts");
        var blockedSource=await service.Inspect(new(importedSource.Items[0].Draft.EntityId,importedSource.Items[1].Draft.EntityId,now),default);
        Check(blockedSource.Status=="unknown" && provider.Calls==probeCount+6,"planner route gate remains closed after successful probes");
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        await Reject<UnauthorizedAccessException>(()=>service.Inspect(req,default),"non-editor cannot inspect control evidence");
        await Reject<UnauthorizedAccessException>(()=>sourcePilot.Run(false,default),"source research requires editor");
        Console.WriteLine("PASS: KG-4.4 access review, provenance, atomic position approvals, cache context/direction, snap quality, separate transfer legs, unknown and immutable route history.");
    }
    private static void Check(bool ok,string name) { if(!ok) throw new Exception("KG-4.4: "+name); }
    private static async Task Reject<T>(Func<Task> action,string name) where T:Exception { try { await action(); } catch(T) { return; } throw new Exception("KG-4.4 expected rejection: "+name); }
}
