using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressCatalogRoundTrip
{
    sealed class NoNetwork:HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>throw new Exception("Acceptance replay must not call external providers");}
    public static async Task Run(bool marketOnly=false)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var real=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        if(real.Database.GetDbConnection().Database!="TravelPlannerDB")throw new Exception("Wrong database");
        async Task<string> RealHash()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await real.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),
            Trips=await real.Itineraries.AsNoTracking().OrderBy(e=>e.ItineraryId).ToArrayAsync(),Activities=await real.ItineraryDestinations.AsNoTracking().OrderBy(e=>e.DestinationId).ToArrayAsync(),
            Snapshots=await real.PlanSnapshots.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync()}));
        var before=await RealHash();
        var entries=await real.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).Where(e=>e.Status=="approved" && e.IsActive && e.CityKey=="dalat").ToArrayAsync();
        var copy=JsonSerializer.Deserialize<LocationCatalogEntry[]>(JsonSerializer.Serialize(entries))!;
        await using var sandbox=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        sandbox.LocationCatalogEntries.AddRange(copy);sandbox.Users.Add(new(){UserId=1,Username="acceptance-copy",Email="acceptance@example.test",PasswordHash="unused"});await sandbox.SaveChangesAsync();
        var actor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AcceptanceCopy"))}};
        var catalog=new LocationCatalogService(sandbox,new CatalogAccess(actor,config));
        int[] updated=marketOnly?[2]:[27,3,7,10,11,36,38,39];var searches=new Dictionary<int,int[]>();
        foreach(var id in updated)
        {
            var e=copy.Single(e=>e.Id==id);var q=e.HouseNumber!=null?e.HouseNumber+" "+e.Street:marketOnly?e.Street!:e.Location.Name;
            searches[id]=(await catalog.Search(q,"Đà Lạt",20,default)).Select(p=>p.CatalogId).ToArray();
            if(!searches[id].Contains(id))throw new Exception("Updated catalog search failed: "+id);
        }
        using var http=new HttpClient(new NoNetwork());var gemini=new GeminiService(http,config);
        var snapshots=new PlanSnapshotService(sandbox,new EphemeralDataProtectionProvider(),actor);
        var ai=new AiItineraryService(sandbox,gemini,snapshots:snapshots);
        var hotel=copy.Single(e=>e.Location.Name=="Dalat Palace Hotel");var bus=copy.Single(e=>e.Id==34);
        var date=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        var input=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=marketOnly?1:3,NumberOfPeople=2,StartDate=date,Budget=10000000,Preferences=marketOnly?"Chợ Đà Lạt":"thiên nhiên",
            ArrivalTime="08:00",DepartureTime="19:00",CheckInTime="14:00",CheckOutTime="11:00",CanStoreLuggage=true,AccommodationCatalogId=hotel.Id,ArrivalCatalogId=bus.Id,DepartureCatalogId=bus.Id};
        var plan=await ai.GenerateItineraryAsync(input)??throw new Exception("Generation failed");
        var visits=plan.Days.SelectMany(d=>d.Destinations).Where(v=>v.PlaceId?.StartsWith("catalog:")==true).ToArray();
        if(visits.Length==0 || !visits.Any(v=>updated.Contains(int.Parse(v.PlaceId![8..]))))throw new Exception("Sample did not exercise updated catalog entries");
        foreach(var v in visits)
        {
            var e=copy.Single(e=>e.Id==int.Parse(v.PlaceId![8..]));
            if(v.Address!=e.Location.Address || v.SourceUrl!=e.SourceUrl || v.SourceReviewedOn!=e.SourceReviewedOn?.ToString("yyyy-MM-dd"))throw new Exception("Generated address/source differs from canonical catalog: "+e.Id);
        }
        // Simulate stale client fields: saving must rebind both address and source by catalog ID.
        var staleVisit=marketOnly?visits.Single(v=>v.PlaceId=="catalog:2"):visits[0];
        staleVisit.Address="STALE_CLIENT_ADDRESS";staleVisit.SourceUrl="https://example.test/stale-client-source";
        var result=JsonSerializer.SerializeToElement(await ai.SaveGeneratedItineraryAsync(new(){GeneratedData=plan,StartDate=date.ToDateTime(TimeOnly.MinValue)},1));
        var idSaved=result.GetProperty("ItineraryId").GetInt32();sandbox.ChangeTracker.Clear();
        var opened=await new ItineraryService(sandbox,config,gemini,null!).GetFullItineraryAsync(idSaved,1)??throw new Exception("Reopen failed");
        var reopened=JsonSerializer.SerializeToElement(opened);var saved=await sandbox.ItineraryDestinations.AsNoTracking().Include(d=>d.Location).ToArrayAsync();
        foreach(var visit in visits)
        {
            var e=copy.Single(e=>e.Id==int.Parse(visit.PlaceId![8..]));var activity=saved.Single(d=>d.LocationId==e.LocationId);
            if(activity.Location!.Address!=e.Location.Address || !activity.Notes!.Contains(e.SourceUrl) || activity.Notes.Contains("stale-client-source"))throw new Exception("Saved/reopened source provenance failed");
        }
        if(reopened.GetRawText().Contains("STALE_CLIENT_ADDRESS") || reopened.GetRawText().Contains("stale-client-source"))throw new Exception("Client fields survived rebind");
        var history=JsonSerializer.SerializeToElement(await snapshots.Read(idSaved,1));
        if(history.GetArrayLength()!=2 || !await sandbox.PlanSnapshots.AllAsync(s=>s.PayloadHash==PlanSnapshotService.Hash(s.PayloadJson)))throw new Exception("Snapshot history failed");
        var after=await RealHash();if(before!=after)throw new Exception("Real data changed during copy acceptance");
        var report=new{Scenario="Current SQL catalog copied to isolated in-memory database",Searches=searches,GeneratedVisitCatalogIds=visits.Select(v=>int.Parse(v.PlaceId![8..])).ToArray(),
            ReopenedTripId=idSaved,SnapshotCount=history.GetArrayLength(),CanonicalSourcesRebound=true,ExistingSqlTripsUnchanged=true,ProtectedBefore=before,ProtectedAfter=after,
            ExternalProviderCalls=0,Limitations=new[]{"No browser interaction", "No SQL insert/transaction validation in this sandbox", "No live Ollama, KG validation or routing provider in this isolated catalog flow"},
            Reopened=reopened,SnapshotHistory=history};
        var dir=marketOnly?"docs/evidence/kg6522-market-acceptance-20261115":"docs/evidence/kg6519-reviewed-addresses-20261112";Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(dir+"/catalog-roundtrip.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{Searches=searches,Visits=visits.Length,SnapshotCount=history.GetArrayLength(),CanonicalSourcesRebound=true,ExistingSqlTripsUnchanged=true,ExternalProviderCalls=0}));
    }
}
