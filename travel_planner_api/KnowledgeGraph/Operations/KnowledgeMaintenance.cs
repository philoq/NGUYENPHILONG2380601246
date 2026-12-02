using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public static class KnowledgeMaintenance
{
    public static async Task Run(IServiceProvider services, string operation, int editorId)
    {
        using var scope = services.CreateScope();
        var legacy = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
        if (editorId <= 0 || !await legacy.Users.AnyAsync(u => u.UserId == editorId)) throw new InvalidOperationException("Tài khoản biên tập không tồn tại.");
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, editorId.ToString()) }, "LocalKnowledgeMaintenance")) };
        try
        {
            scope.ServiceProvider.GetRequiredService<CatalogAccess>().RequireEditor();
            var knowledge = scope.ServiceProvider.GetRequiredService<KnowledgeGraphService>();
            if(operation is "data-quality-preview" or "data-quality-import" or "data-quality-refresh-preview" or "data-quality-refresh-import" or "identity-sample-preview" or "identity-sample-import" or "southern-references-preview" or "southern-references-import" or "city-references-preview" or "city-references-import")
            {
                var quality=scope.ServiceProvider.GetRequiredService<KgDataQualityPilot>();
                var refresh=operation.Contains("refresh");
                var identitySample=operation.StartsWith("identity-sample");
                var batch = operation switch
                {
                    "southern-references-preview" or "southern-references-import" => KgReferenceBatch.Southern,
                    "city-references-preview" or "city-references-import" => KgReferenceBatch.City,
                    _ => KgReferenceBatch.None
                };
                var qualityPreview=await quality.Run(false,default,refresh:refresh,identitySample:identitySample,referenceBatch:batch);
                Console.WriteLine(JsonSerializer.Serialize(operation.EndsWith("import")?await quality.Run(true,default,qualityPreview.PreviewHash,refresh,identitySample,batch):qualityPreview));
                return;
            }
            if(operation=="planner-preview")
            {
                var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Asia/Ho_Chi_Minh").DateTime);
                var request=new TravelPlannerAPI.DTOs.AiItineraryRequest { Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2,StartDate=today.AddDays(1),
                    ArrivalTime="10:00",DepartureTime="11:00",CheckInTime="14:00",CheckOutTime="12:00",StayArea="center",CanStoreLuggage=false };
                var scenario=scope.ServiceProvider.GetRequiredService<IConfiguration>()["PlannerPreview:Scenario"];
                if(scenario is "departure-lunch" or "sample-hotel")
                {
                    request.DepartureTime="14:00"; request.CanStoreLuggage=true; request.Transport="motorbike";
                    request.ArrivalPlace="nhà xe Phương Trang"; request.DeparturePlace="nhà xe Phương Trang";
                }
                if(scenario=="sample-hotel")
                {
                    request.ArrivalTime="06:00"; request.Transport="taxi";
                    request.Accommodation="Marigold Hotel Dalat — 83 Bùi Thị Xuân, Đà Lạt";
                    request.ArrivalPlace="Phương Trang — 01 Tô Hiến Thành, Đà Lạt, Lâm Đồng"; request.DeparturePlace=request.ArrivalPlace;
                }
                Console.WriteLine(JsonSerializer.Serialize(await scope.ServiceProvider.GetRequiredService<IAiItineraryService>().GenerateItineraryAsync(request)));
                return;
            }
            if(operation is "access-source-preview" or "access-source-import" or "access-source-probe")
            {
                var sourcePilot=scope.ServiceProvider.GetRequiredService<KgAccessSourcePilot>();
                if(operation=="access-source-probe") { Console.WriteLine(JsonSerializer.Serialize(await sourcePilot.Probe(default))); return; }
                var sourcePreview=await sourcePilot.Run(false,default);
                Console.WriteLine(JsonSerializer.Serialize(operation=="access-source-import"?await sourcePilot.Run(true,default,sourcePreview.PreviewHash):sourcePreview));
                return;
            }
            if(operation=="access-pilot-report")
            {
                Console.WriteLine(JsonSerializer.Serialize(await scope.ServiceProvider.GetRequiredService<KgAccessPilot>().Report(default)));
                return;
            }
            if(operation is "pricing-pilot" or "pricing-pilot-preview")
            {
                Console.WriteLine(JsonSerializer.Serialize(await KgPricingPilot.Run(scope.ServiceProvider.GetRequiredService<KgPricingIntake>(),operation=="pricing-pilot",default)));
                return;
            }
            if (operation == "operating-pilot")
            {
                Console.WriteLine(JsonSerializer.Serialize(await KgOperatingPilot.Import(scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>(),
                    legacy,scope.ServiceProvider.GetRequiredService<KgOperatingReview>(),scope.ServiceProvider.GetRequiredService<CatalogAccess>(),default)));
                return;
            }
            if (operation == "upgrade")
            {
                await scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>().Database.MigrateAsync();
                await knowledge.InitializeContract(default);
                await knowledge.InitializeOperationalContract(default);
                await knowledge.InitializePricingContract(default);
                Console.WriteLine(JsonSerializer.Serialize(await knowledge.Status(default))); return;
            }
            if (operation == "reparse")
            {
                Console.WriteLine(JsonSerializer.Serialize(await scope.ServiceProvider.GetRequiredService<KgIngestionService>().Reprocess(default))); return;
            }
            if (operation == "collect")
            {
                var ingestion = scope.ServiceProvider.GetRequiredService<KgIngestionService>();
                var job = await ingestion.Submit(new(), default);
                Console.WriteLine(JsonSerializer.Serialize(new { job.Id, job.Status, job.Limit }));
                for (var step = 0; step < 33; step++)
                {
                    if (!await ingestion.ExecuteNext(default)) break;
                    Console.WriteLine(JsonSerializer.Serialize(new { Step = step + 1 }));
                }
                var collectorDb = scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
                var state = await collectorDb.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id);
                var items = await collectorDb.IngestionItems.AsNoTracking().Where(i => i.JobId == job.Id).ToListAsync();
                Console.WriteLine(JsonSerializer.Serialize(new { state.Id, state.Status, state.LastErrorCode, state.NextAttemptAt,
                    Total = items.Count, Completed = items.Count(i => i.Status == "completed"), Quarantined = items.Count(i => i.Status == "quarantined"),
                    Unchanged = items.Count(i => i.Status == "unchanged"), Failed = items.Count(i => i.Status == "failed") })); return;
            }
            var preview = await knowledge.Import(new(), default);
            Console.WriteLine(JsonSerializer.Serialize(operation == "import" ?
                await knowledge.Import(new(true, preview.Preview.PreviewHash), default) : preview));
        }
        finally { accessor.HttpContext = null; }
    }
}
