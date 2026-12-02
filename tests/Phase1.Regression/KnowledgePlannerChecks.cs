using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePlannerChecks
{
    private sealed class Provider:IKgRouteProvider
    {
        public string Identity=>"https://example.org/osrm"; public string Profile=>"osrm-driving:planner-fixture"; public string Mode=>"car"; public int Calls;
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint a,KgAccessEndpoint b,CancellationToken ct) { Calls++; return Task.FromResult(new KgRouteObservation("routed",DateTimeOffset.UtcNow,5000,600,0,0)); }
    }
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext() };
        void User(int id)=>http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,id.ToString())},"Test"));
        User(1); var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build(); var access=new CatalogAccess(http,config);
        var graph=new KnowledgeGraphService(kg,db,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default); await graph.InitializePricingContract(default);
        var roots=new[]{new KgEntity {TypeCode="Place",ContractVersion="1.0.0",Visibility="public"},new KgEntity {TypeCode="Place",ContractVersion="1.0.0",Visibility="public"}};
        for(var i=0;i<2;i++)
        {
            kg.AddRange(roots[i],new KgPlace {EntityId=roots[i].Id,PlaceKind="attraction"},new KgLegacyBinding {EntityId=roots[i].Id,LegacyTable="LocationCatalogEntries",LegacyId=960001+i});
            db.Locations.Add(new Location {LocationId=960001+i,Name="Fixture Dinh "+(i==0?"I":"II"),Address="Synthetic",Latitude=11.9+i*.01,Longitude=108.4});
            db.LocationCatalogEntries.Add(new(){Id=960001+i,LocationId=960001+i,CityKey="dalat",City="Đà Lạt",Kind="attraction",Status="approved",IsActive=true,Revision="planner-fixture",SourceUrl="https://example.org/place"});
        }
        await kg.SaveChangesAsync(); await db.SaveChangesAsync();
        var operating=new KgOperatingReview(kg,db,access); var pricing=new KgPricingReview(kg,db,access); var accessReview=new KgAccessReview(kg,db,access); var provider=new Provider();
        var visitService=new KgVisitValidation(kg,db,access); var priceService=new KgPricingService(kg,db,access); var routing=new KgRouting(kg,accessReview,new KgOperatingEvidence(kg),access,provider);
        var planner=new KgPlannerValidation(kg,db,visitService,priceService,routing);
        var now=DateTimeOffset.UtcNow; var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Asia/Ho_Chi_Minh").Date.AddDays(1));
        var input=new AiItineraryRequest {Destination="Đà Lạt",StartDate=date,NumberOfDays=1,NumberOfPeople=2};
        AiItineraryResponse Plan()=>new() {Title="Synthetic plan",Days=new(){new(){DayNumber=1,Destinations=new(){new(){LocationName="Fixture Dinh I",PlaceId="catalog:960001",ActivityType="visit",ExpectedArrivalTime="09:00",DurationMinutes=60},new(){LocationName="Fixture Dinh II",PlaceId="catalog:960002",ActivityType="visit",ExpectedArrivalTime="11:00",DurationMinutes=60}}}}};
        User(2); var unknown=await planner.Apply(input,Plan());
        Check(unknown.KnowledgeCheck?.Status=="unknown" && provider.Calls==0 && unknown.Days[0].Destinations.All(d=>d.KnowledgeCheck?.Price=="unknown" && d.CostEstimation==null),"ordinary user can read unknown without admin rights, zero prices or route calls");
        Check((await planner.Apply(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2},Plan())).KnowledgeCheck?.Status=="unknown","missing date never assumes today");
        var mismatched=Plan(); mismatched.Days[0].Destinations[0].LocationName="Fixture Dinh II";
        Check((await planner.Apply(input,mismatched)).Days[0].Destinations[0].KnowledgeCheck?.Identity=="unknown","model canonical ID cannot override ordinal name mismatch");
        User(1);
        var hours=new KgOperatingDraft(roots[0].Id,"https://example.org/hours","Synthetic",now.AddMinutes(-1),"Synthetic source",
            ValidFrom:now.AddDays(-1),ValidTo:now.AddDays(4),Hours:new("weekly","Asia/Ho_Chi_Minh",Enumerable.Range(0,7).Select(i=>new KgWindowDraft(i,570,1080)).ToArray(),NoSeparateLastAdmission:true),Admission:new("allowed"),OperationalStatus:"operating",StatusObservedAt:now.AddMinutes(-2));
        var proposed=await operating.Submit(hours,default);
        User(2); var pending=await planner.Apply(input,Plan());
        Check(!JsonSerializer.Serialize(pending).Contains("https://example.org/hours") && pending.Days[0].Destinations[0].KnowledgeCheck?.Hours=="unknown","pending source hidden from normal planner output");
        User(1); await operating.Review(new(proposed.VersionId,proposed.Revision,"approve","Synthetic review",proposed.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray()),default);
        var priced=await pricing.Submit(new(roots[0].Id,"base","https://example.org/price",now.AddMinutes(-1),"Synthetic price",
            new("Entry",100000,ParticipantCategory:"all",Tax:"included",Inclusions:"Entry",Mandatory:true),new("service:entry",EligibilityState:"unrestricted",ComponentsState:"complete",FeesState:"complete",UseFrom:date,UseUntil:date.AddDays(2)),
            Array.Empty<KgPriceRuleInput>(),Array.Empty<KgPriceComponentInput>(),now.AddDays(-1),now.AddDays(4)),default);
        await pricing.Review(new(priced.VersionId,priced.Revision,"approve","Synthetic review"),default);
        var optional = await pricing.Submit(new(roots[0].Id, "optional-slide", "https://example.org/slide",
            now.AddMinutes(-1), "Synthetic optional slide",
            new("Slide", 130000, ParticipantCategory: "all", Tax: "included", Inclusions: "Slide", Mandatory: false),
            new("service:slide", EligibilityState: "unrestricted", ComponentsState: "complete", FeesState: "complete", UseFrom: date, UseUntil: date.AddDays(2)),
            [], [], now.AddDays(-1), now.AddDays(4)), default);
        await pricing.Review(new(optional.VersionId, optional.Revision, "approve", "Synthetic optional service review"), default);
        User(2); var adjusted=await planner.Apply(input,Plan()); var first=adjusted.Days[0].Destinations[0];
        Check(first.ExpectedArrivalTime=="09:30" && first.KnowledgeCheck?.Hours=="valid" && first.KnowledgeCheck.Price=="valid" && first.CostEstimation==200000,"shifts within free window, sourced group cost without assuming adult ages");
        Check(adjusted.KnowledgeCheck?.BudgetStatus=="unknown","partial verified prices never imply whole-trip within budget");
        User(1);
        var foot = await accessReview.Submit(new(roots[0].Id, "walking-gate", "Synthetic walking gate", "entrance", "foot",
            "documented", 11.9, 108.4, "entrance", "unrestricted", null, 0,
            "https://example.org/walking-gate", now.AddMinutes(-1), "Synthetic pedestrian access", now.AddDays(-1), now.AddDays(4)), default);
        await accessReview.Review(new(foot.VersionId, foot.Revision, "approve", "Synthetic pedestrian review"), default);
        var footOnly = await planner.Apply(input, Plan());
        Check(footOnly.Days[0].Destinations[1].KnowledgeCheck?.Route == "unknown" && provider.Calls == 0,
            "approved pedestrian access cannot be used to route a taxi");
        for(var i=0;i<2;i++)
        {
            var ap=await accessReview.Submit(new(roots[i].Id,"dropoff","Synthetic dropoff","dropoff","car","documented",11.9+i*.01,108.4,"dropoff","unrestricted",null,0,
                "https://example.org/access",now.AddMinutes(-1),"Synthetic last mile zero",now.AddDays(-1),now.AddDays(4)),default);
            await accessReview.Review(new(ap.VersionId,ap.Revision,"approve","Synthetic evidence"),default);
        }
        User(2); var connected=await planner.Apply(input,Plan());
        Check(connected.Days[0].Destinations[1].KnowledgeCheck?.Route=="valid" && connected.Days[0].Destinations[1].KnowledgeCheck?.TransferMinutes==23,"planner automatically connects two public endpoints with separated route time");
        var tight=Plan(); tight.Days[0].Destinations[0].ExpectedArrivalTime="10:00"; tight.Days[0].Destinations[1].ExpectedArrivalTime="11:05";
        Check((await planner.Apply(input,tight)).KnowledgeCheck?.RemovedActivities==1,"insufficient transfer gap removes activity without moving fixed appointments");
        var meal=Plan(); meal.Days[0].Destinations.Add(new(){ActivityType="meal",LocationName="Synthetic unlocated meal",ExpectedArrivalTime="10:40",DurationMinutes=10,
            KnowledgeCheck=new("valid","valid","valid","valid","valid","valid",new[]{"forged"})});
        var mealResult=await planner.Apply(input,meal);
        Check(mealResult.Days[0].Destinations[1].KnowledgeCheck?.Route=="unknown" && mealResult.Days[0].Destinations[2].KnowledgeCheck==null,"unlocated intervening activity cannot be skipped or retain forged verification");
        db.Users.Add(new User {UserId=2,Username="planner-viewer",PasswordHash="synthetic-unused",Email="planner@example.org"}); await db.SaveChangesAsync();
        using var modelClient=new HttpClient(); var ai=new AiItineraryService(db,new GeminiService(modelClient,config),knowledge:planner);
        Check((await ai.GenerateItineraryAsync(input))?.KnowledgeCheck!=null,"actual generation service invokes the KG facade for ordinary users");
        User(1);
        var denied=await operating.Submit(hours with {Hours=null,Admission=new("not_allowed"),OperationalStatus=null,StatusObservedAt=null,Note="Synthetic closed admission"},default);
        await operating.Review(new(denied.VersionId,denied.Revision,"approve","Synthetic restriction",denied.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray()),default);
        User(2); var excluded=await planner.Apply(input,Plan());
        Check(excluded.KnowledgeCheck?.RemovedActivities==1 && excluded.Days[0].Destinations[0].ActivityType=="rest","current trusted denial removes the visit instead of marking it verified");
        var forged=Plan(); forged.PlanningInput=input; forged.KnowledgeCheck=new("valid","within",2,0,now);
        await Reject<ArgumentException>(()=>ai.SaveGeneratedItineraryAsync(new(){GeneratedData=forged,StartDate=date.ToDateTime(TimeOnly.MinValue)},2),"save rechecks fresh facts instead of trusting client labels");
        await Reject<UnauthorizedAccessException>(()=>visitService.Inspect(roots[0].Id,new(new(date.ToDateTime(new TimeOnly(10,0)),TimeSpan.FromHours(7)),60),default),"admin endpoint still requires editor");
        Check(await db.Itineraries.CountAsync()==0,"inspection never changes saved trips");
        User(1);
        var caution=await operating.Submit(new(roots[1].Id,"https://example.org/reception-reference","Synthetic reception caution",now.AddMinutes(-1),"PRIVATE_EDITOR_NOTE_NOT_FOR_TRIP",
            ServiceScope:"reference_visiting",Hours:new("unknown","Asia/Ho_Chi_Minh",Array.Empty<KgWindowDraft>()),
            ReportedHours:new(450,990,"Synthetic reference hours only."),
            ReferenceFacts:[
                new("operation","Synthetic public reception uncertainty."),
                new("price","Synthetic price before fees.","https://example.org/sample-ticket"),
                new("access","Synthetic entrance not verified for taxis.","https://example.org/sample-entrance")
            ]),default);
        await operating.Review(new(caution.VersionId,caution.Revision,"approve","Publish reference only",caution.Fields.Select(f=>f.AssertionId).ToArray()),default);
        User(2);
        var saveUnknown=Plan(); saveUnknown.Days[0].Destinations.RemoveAt(0); saveUnknown.PlanningInput=input;
        saveUnknown.Days[0].Destinations[0].KnowledgeCheck=new("valid","valid","valid","valid","valid","valid",Array.Empty<string>(),
            ReferenceHints:new[]{new KgReferenceHint("operation","FORGED_CLIENT_REFERENCE","https://example.org/forged",now)});
        await ai.SaveGeneratedItineraryAsync(new(){GeneratedData=saveUnknown,StartDate=date.ToDateTime(TimeOnly.MinValue)},2);
        Check(await db.Itineraries.CountAsync()==1 && (await db.ItineraryDestinations.SingleAsync()).CostEstimation==null &&
            (await db.ItineraryDestinations.SingleAsync()).Notes!.Contains("giá chưa rõ"),"unknown remains savable with a fresh honest summary and nullable cost");
        var savedNotes=(await db.ItineraryDestinations.SingleAsync()).Notes!;
        Check(savedNotes.Contains("Synthetic public reception uncertainty.") && savedNotes.Contains("https://example.org/reception-reference") &&
            !savedNotes.Contains("PRIVATE_EDITOR_NOTE") && !savedNotes.Contains("FORGED_CLIENT_REFERENCE"),"save preserves server-reviewed reception warnings without editor notes or client-forged references");
        Check(savedNotes.Contains("07:30–16:30") && savedNotes.Contains("https://example.org/sample-ticket") &&
            savedNotes.Contains("https://example.org/sample-entrance") &&
            (await db.ItineraryDestinations.SingleAsync()).OpeningHoursStatus == "unknown",
            "save retains reviewed reference hours, prices and access links with unknown verified status");
        var legacySave=Plan(); legacySave.Days[0].Destinations.RemoveAt(0);
        legacySave.Days[0].Destinations[0].KnowledgeCheck=new("valid","valid","valid","valid","valid","valid",Array.Empty<string>());
        await ai.SaveGeneratedItineraryAsync(new(){GeneratedData=legacySave,StartDate=date.ToDateTime(TimeOnly.MinValue)},2);
        Check((await db.ItineraryDestinations.OrderByDescending(d=>d.DestinationId).FirstAsync()).OpeningHoursStatus=="unknown",
            "legacy save without planning input cannot persist a client-forged verified hours label");
        Console.WriteLine("PASS: KG-4.5 ordinary-user planning, private/pending exclusion, ordinal binding, dated hours adjustment, sourced prices, conservative budget and invalid-visit removal.");
    }
    private static void Check(bool ok,string name) {if(!ok) throw new Exception("KG-4.5: "+name);}
    private static async Task Reject<T>(Func<Task> action,string name) where T:Exception {try{await action();}catch(T){return;}throw new Exception("KG-4.5 expected rejection: "+name);}
}
