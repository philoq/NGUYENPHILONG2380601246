using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerWorker;

var probe=args.Contains("--check");
var openingHoursOnce=args.Contains("--opening-hours-once");
var hostArgs=args.Where(a=>a is not ("--check" or "--opening-hours-once")).ToArray();
var builder=Host.CreateApplicationBuilder(hostArgs);
var shared=WorkerConfiguration.ResolveDirectory(Environment.GetEnvironmentVariable("TRAVEL_PLANNER_SHARED_CONFIG_DIR"),Directory.GetCurrentDirectory(),AppContext.BaseDirectory);
WorkerConfiguration.Load(builder.Configuration,shared,builder.Environment.EnvironmentName,AppContext.BaseDirectory,hostArgs);
builder.Services.ConfigureDatabase(builder.Configuration);
builder.Services.AddKnowledgeGraphServices();
builder.Services.AddKnowledgeBackgroundWorkers(builder.Configuration);
using var host=builder.Build();
// Never applies migrations or creates an HTTP server. Fail clearly before starting loops.
using(var scope=host.Services.CreateScope())
{
    var kg=scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
    if(!await kg.Database.CanConnectAsync())throw new InvalidOperationException("Worker không kết nối được SQL.");
    if((await kg.Database.GetPendingMigrationsAsync()).Any())throw new InvalidOperationException("KG còn migration chưa áp dụng; dừng Worker và nâng cấp schema bằng quy trình hiện có.");
    _=new AddressSourceRegistry(builder.Configuration).Read();
    if(KgAddressScheduleOptions.Read(builder.Configuration).Error!=null)throw new InvalidOperationException("Cấu hình lịch địa chỉ không hợp lệ.");
}
host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WorkerHost").LogInformation(
    "KG Worker ready ({Environment}); SQL and KG schema verified. No HTTP listener. Ingestion enabled: {Ingestion}; address schedule enabled: {AddressSchedule}.",
    builder.Environment.EnvironmentName,builder.Configuration.GetValue<bool>("KnowledgeGraph:IngestionEnabled"),KgAddressScheduleOptions.Read(builder.Configuration).Enabled);
if(probe)return;
if(openingHoursOnce)
{
    using var scope=host.Services.CreateScope();
    var discovery=scope.ServiceProvider.GetRequiredService<KgOpeningHoursDiscovery>();
    Console.WriteLine($"Opening hours discovery processed {await discovery.RunDue(CancellationToken.None)} places.");
    return;
}
await host.RunAsync();
