using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Middlewares;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Opt-in test host only. No SQL registration, real source collection or model calls.
internal static class KnowledgeAcceptanceUi
{
    private sealed class State
    {
        public Guid[] Roots = Array.Empty<Guid>();
        public SemaphoreSlim Gate = new(1,1);
    }
    private sealed class RouteProvider:IKgRouteProvider
    {
        public string Identity=>"https://example.org/kg-acceptance/osrm";
        public string Profile=>"osrm-driving:SYNTHETIC";
        public string Mode=>"car";
        public Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct)
            =>Task.FromResult(new KgRouteObservation("routed",DateTimeOffset.UtcNow,5000,600,0,0,"SYNTHETIC"));
    }
    private sealed class Engine(State state,KgOperatingReview operating,KgPlannerValidation planner,AiItineraryService save):IAiItineraryService
    {
        public async Task<AiItineraryResponse?> GenerateItineraryAsync(AiItineraryRequest request)
        {
            if(request.NumberOfDays!=1) throw new ArgumentException("Môi trường KIỂM THỬ: chọn 1 ngày, 2 người và case:valid / case:closed / case:transfer / case:save-change.");
            var scenario=(request.Preferences??"").Trim();
            if(scenario is not ("case:valid" or "case:closed" or "case:transfer" or "case:save-change"))
                throw new ArgumentException("Chọn case:valid, case:closed, case:transfer hoặc case:save-change. Chỉ dữ liệu mô phỏng trong bộ nhớ.");
            await state.Gate.WaitAsync();
            try
            {
                var now=DateTimeOffset.UtcNow;
                var date=request.StartDate??DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime.AddDays(1));
                request.StartDate=date;
                for(var i=0;i<2;i++)
                {
                    var draft=new KgOperatingDraft(state.Roots[i],"https://example.org/kg-acceptance/operating-"+i,
                        "SYNTHETIC fixture",now.AddMinutes(-1),"SYNTHETIC ONLY, not evidence for any real place",
                        ValidFrom:now.AddDays(-2),ValidTo:now.AddDays(4),
                        Hours:new("weekly","Asia/Ho_Chi_Minh",Enumerable.Range(0,7).Select(d=>new KgWindowDraft(d,540,1080)).ToArray(),NoSeparateLastAdmission:true),
                        Admission:new("allowed"),OperationalStatus:"operating",StatusObservedAt:now.AddMinutes(-2),
                        Exceptions:scenario=="case:closed" && i==0?new[]{new KgExceptionDraft(date,"closed",100,Array.Empty<KgWindowDraft>(),true)}:null);
                    await Approve(operating,draft);
                }
                var plan=new AiItineraryResponse {Title="[KIỂM THỬ KG-4] "+scenario,
                    PlanningMethod="MÔ PHỎNG KIỂM THỬ — không phải lịch hoặc dữ liệu du lịch thực tế",
                    Warnings=new(){"Dữ liệu tổng hợp, nguồn example.org, cơ sở dữ liệu InMemory tách biệt. Không dùng kết quả này để đi du lịch hoặc nghiệm thu dữ liệu thật."},
                    Days=new(){new(){DayNumber=1,Destinations=new(){
                        new(){LocationName="Điểm A (mô phỏng KG-4)",PlaceId="catalog:992001",ActivityType="visit",ExpectedArrivalTime="09:00",DurationMinutes=60,Notes="DỮ LIỆU KIỂM THỬ, không phải địa điểm thật."},
                        new(){LocationName="Điểm B (mô phỏng KG-4)",PlaceId="catalog:992002",ActivityType="visit",ExpectedArrivalTime=scenario=="case:transfer"?"10:05":"10:30",DurationMinutes=60,Notes="DỮ LIỆU KIỂM THỬ, tuyến và giá đều tổng hợp."}
                    }}}};
                var result=await planner.Apply(request,plan);
                if(scenario=="case:save-change")
                    await Approve(operating,new(state.Roots[0],"https://example.org/kg-acceptance/operating-0","SYNTHETIC post-generation restriction",now.AddMinutes(-1),
                        "Simulates evidence changing between generate and save",ValidFrom:now.AddDays(-2),ValidTo:now.AddDays(4),Admission:new("not_allowed")));
                return result;
            }
            finally { state.Gate.Release(); }
        }
        public async Task<object> SaveGeneratedItineraryAsync(AiSaveRequest request,int currentUserId)
        {
            await state.Gate.WaitAsync();
            try { return await save.SaveGeneratedItineraryAsync(request,currentUserId); }
            finally { state.Gate.Release(); }
        }
    }
    private static async Task Approve(KgOperatingReview review,KgOperatingDraft draft)
    {
        var row=await review.Submit(draft,default);
        await review.Review(new(row.VersionId,row.Revision,"approve","SYNTHETIC test-only review",row.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray()),default);
    }
    private static async Task<WebApplication> Build()
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {EnvironmentName="Testing",ContentRootPath=Path.GetFullPath("travel_planner_api")});
        // Reuse local JWT validation only, never copy or print the key. Database configuration is never registered.
        builder.Configuration.AddJsonFile("appsettings.Development.json",optional:true).AddEnvironmentVariables();
        builder.Configuration["Catalog:EditorUserIds:0"]="1";
        builder.Configuration["KnowledgeGraph:IngestionEnabled"]="false";
        builder.Configuration["TravelMaps:AutomaticEnabled"]="false";
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(o=>o.Listen(IPAddress.Loopback,5014));
        var name="KgAcceptance_"+Guid.NewGuid().ToString("N");
        builder.Services.AddDbContext<TravelPlannerDbContext>(o=>o.UseInMemoryDatabase(name).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        builder.Services.AddDbContext<KnowledgeGraphDbContext>(o=>o.UseInMemoryDatabase("kg-"+name).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        builder.Services.ConfigureJwt(builder.Configuration);
        builder.Services.AddApplicationServices();
        builder.Services.AddSingleton<State>();
        builder.Services.AddSingleton<IKgRouteProvider,RouteProvider>();
        builder.Services.AddScoped<AiItineraryService>();
        builder.Services.AddScoped<IAiItineraryService,Engine>();
        builder.Services.AddCors(o=>o.AddPolicy("Fixture",p=>p.WithOrigins("http://localhost:3014").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
        builder.Services.AddControllers().AddApplicationPart(typeof(AiItineraryController).Assembly);
        var app=builder.Build();
        app.UseMiddleware<GlobalExceptionMiddleware>(); app.UseCors("Fixture"); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        using var scope=app.Services.CreateScope();
        var services=scope.ServiceProvider;
        var actor=services.GetRequiredService<IHttpContextAccessor>(); actor.HttpContext=Actor();
        try
        {
            var db=services.GetRequiredService<TravelPlannerDbContext>(); var kg=services.GetRequiredService<KnowledgeGraphDbContext>();
            if(!db.Database.IsInMemory() || !kg.Database.IsInMemory()) throw new InvalidOperationException("Acceptance fixtures require InMemory for BOTH databases.");
            var graph=services.GetRequiredService<KnowledgeGraphService>();
            await graph.InitializeContract(default); await graph.InitializeOperationalContract(default); await graph.InitializePricingContract(default);
            db.Users.Add(new(){UserId=1,Username="KG-acceptance-fixture",Email="fixture@example.org",PasswordHash="synthetic-unused"});
            var roots=Enumerable.Range(0,2).Select(_=>new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public"}).ToArray();
            services.GetRequiredService<State>().Roots=roots.Select(r=>r.Id).ToArray();
            for(var i=0;i<2;i++)
            {
                kg.AddRange(roots[i],new KgPlace{EntityId=roots[i].Id,PlaceKind="attraction"},new KgLegacyBinding{EntityId=roots[i].Id,LegacyTable="LocationCatalogEntries",LegacyId=992001+i});
                db.Locations.Add(new(){LocationId=992001+i,Name=$"Điểm {(i==0?"A":"B")} (mô phỏng KG-4)",Address="SYNTHETIC",Latitude=11.9+i*.01,Longitude=108.4});
                db.LocationCatalogEntries.Add(new(){Id=992001+i,LocationId=992001+i,CityKey="dalat",City="Đà Lạt",Kind="attraction",Status="approved",IsActive=true,Revision="synthetic-fixture",SourceUrl="https://example.org/kg-acceptance"});
            }
            await db.SaveChangesAsync(); await kg.SaveChangesAsync();
            var now=DateTimeOffset.UtcNow; var date=DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
            for(var i=0;i<2;i++)
            {
                var prices=services.GetRequiredService<KgPricingReview>();
                var price=await prices.Submit(new(roots[i].Id,"synthetic-entry","https://example.org/kg-acceptance/price",now.AddMinutes(-1),"SYNTHETIC only",
                    new("Synthetic entry",100000,ParticipantCategory:"all",Tax:"included",Inclusions:"Synthetic mandatory entry",Mandatory:true),
                    new("service:synthetic-entry",EligibilityState:"unrestricted",ComponentsState:"complete",FeesState:"complete",UseFrom:date,UseUntil:date.AddDays(3)),
                    Array.Empty<KgPriceRuleInput>(),Array.Empty<KgPriceComponentInput>(),now.AddDays(-2),now.AddDays(4)),default);
                await prices.Review(new(price.VersionId,price.Revision,"approve","SYNTHETIC test fixture"),default);
                var access=services.GetRequiredService<KgAccessReview>();
                var point=await access.Submit(new(roots[i].Id,"synthetic-dropoff","SYNTHETIC dropoff","dropoff","car","documented",11.9+i*.01,108.4,"dropoff","unrestricted",null,0,
                    "https://example.org/kg-acceptance/access",now.AddMinutes(-1),"SYNTHETIC: walk=0 is declared only in this test",now.AddDays(-2),now.AddDays(4)),default);
                await access.Review(new(point.VersionId,point.Revision,"approve","SYNTHETIC only"),default);
            }
        }
        finally { actor.HttpContext=null; }
        return app;
    }
    private static DefaultHttpContext Actor()=>new(){User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"SyntheticFixture"))};
    public static async Task RunServer()
    {
        await using var app=await Build();
        Console.WriteLine("SYNTHETIC KG-4 UI fixture: API 127.0.0.1:5014; frontend localhost:3014. InMemory only; stop to discard. No real operational evidence.");
        await app.RunAsync();
    }
    public static async Task Check()
    {
        await using var app=await Build();
        using var scope=app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext=Actor();
        var service=scope.ServiceProvider.GetRequiredService<IAiItineraryService>(); var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
        var date=DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime.AddDays(1));
        foreach(var scenario in new[]{"case:valid","case:closed","case:transfer","case:save-change"})
        {
            var result=(await service.GenerateItineraryAsync(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2,StartDate=date,Preferences=scenario}))!;
            if(scenario=="case:valid" && (result.Days[0].Destinations[1].KnowledgeCheck?.Route!="valid" || result.Days[0].Destinations[0].CostEstimation!=200000)) throw new Exception("Valid fixture failed");
            if(scenario is "case:closed" or "case:transfer" && !(result.KnowledgeCheck?.RemovedActivities>=1)) throw new Exception("Invalid fixture was not adjusted");
            if(scenario=="case:save-change")
            {
                var count=await db.Itineraries.CountAsync();
                try { await service.SaveGeneratedItineraryAsync(new(){GeneratedData=result,StartDate=date.ToDateTime(TimeOnly.MinValue)},1); throw new Exception("Stale plan was saved"); }
                catch(ArgumentException ex) when(ex.Message.Contains("Dữ liệu KG hiện không còn phù hợp")) { }
                if(await db.Itineraries.CountAsync()!=count) throw new Exception("Rejected fixture save wrote a trip");
            }
            Console.WriteLine("PASS: isolated synthetic "+scenario);
        }
    }
}
