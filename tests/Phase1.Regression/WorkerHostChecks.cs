using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerWorker;

internal static class WorkerHostChecks
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    public static async Task Run()
    {
        var root=Directory.GetCurrentDirectory();var shared=WorkerConfiguration.ResolveDirectory(null,root,AppContext.BaseDirectory);
        Check(shared==Path.GetFullPath("travel_planner_api"),"worker resolves shared source configuration from repository root");
        Check(WorkerConfiguration.ResolveDirectory(shared,root,root)==shared,"explicit shared directory is supported");
        try{WorkerConfiguration.ResolveDirectory(Path.Combine(root,"tmp","missing-worker-settings"),root,root);throw new Exception("Missing directory accepted");}catch(InvalidOperationException){Console.WriteLine("PASS missing explicit directory fails instead of silently using another configuration");}
        var loaded=new ConfigurationManager();WorkerConfiguration.Load(loaded,shared,"Development",Path.GetFullPath("travel_planner_worker"),[]);
        Check(loaded.GetValue<int>("Catalog:EditorUserIds:0")==1&&new AddressSourceRegistry(loaded).Read().Sources.Length==7,"shared editor grants and source registry are reused");
        WorkerConfiguration.Load(loaded,shared,"Development",Path.GetFullPath("travel_planner_worker"),["--KnowledgeGraph:Workers:Enabled=false"]);
        Check(!loaded.GetValue<bool>("KnowledgeGraph:Workers:Enabled"),"command-line disable overrides worker settings");
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["KnowledgeGraph:IngestionEnabled"]="true",["KnowledgeGraph:AddressDiscovery:Schedule:Enabled"]="false"}).Build();
        var apiServices=new ServiceCollection();apiServices.AddSingleton<IConfiguration>(config);apiServices.AddLogging();apiServices.AddApplicationServices();
        bool IsKg(ServiceDescriptor d)=>d.ServiceType==typeof(IHostedService)&&d.ImplementationType is Type t&&(t==typeof(KgIngestionWorker)||t==typeof(KgAddressScheduleWorker));
        Check(!apiServices.Any(IsKg),"API application services never start KG background loops");
        apiServices.AddKnowledgeBackgroundWorkers(config);apiServices.AddKnowledgeBackgroundWorkers(config);
        Check(apiServices.Count(IsKg)==2,"worker host registers exactly two KG loops even if called twice");
        config["KnowledgeGraph:Workers:Enabled"]="false";var off=new ServiceCollection();off.AddKnowledgeBackgroundWorkers(config);
        Check(!off.Any(d=>d.ServiceType==typeof(IHostedService)),"worker kill switch prevents registration");config["KnowledgeGraph:Workers:Enabled"]="true";
        var mainId=Guid.NewGuid().ToString();var kgId=Guid.NewGuid().ToString();
        var builder=new HostBuilder().ConfigureLogging(log=>log.ClearProviders()).ConfigureServices(services=>{
            services.AddSingleton<IConfiguration>(config);
            services.AddDbContext<TravelPlannerDbContext>(o=>o.UseInMemoryDatabase(mainId));
            services.AddDbContext<KnowledgeGraphDbContext>(o=>o.UseInMemoryDatabase(kgId).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.AddKnowledgeGraphServices();services.AddKnowledgeBackgroundWorkers(config);
        });
        using var worker=builder.Build();Check(worker.Services.GetService<IServer>()==null,"worker has no HTTP server or port binding");
        await worker.StartAsync();
        using(var scope=worker.Services.CreateScope())
        {
            var kg=scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
            Check(await kg.WorkerStates.AnyAsync(s=>s.Key=="wikidata-collector"),"standalone host writes collector heartbeat without an API process");
            var schedule=scope.ServiceProvider.GetRequiredService<KgAddressSchedule>();
            await schedule.Heartbeat(new string('a',32),"cycle_ok",default);
            var status=JsonSerializer.SerializeToElement(await schedule.Status());
            Check(status.GetProperty("Runtime").GetString()=="standalone_worker"&&status.GetProperty("HeartbeatRecent").GetBoolean(),"API-readable status reports standalone address worker heartbeat");
            Check(!await scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>().Itineraries.AnyAsync(),"worker heartbeat does not create user trips");
        }
        using(var api=new HostBuilder().Build()){await api.StartAsync();await api.StopAsync();}
        Check(!worker.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested,"stopping an independent API host does not stop worker lifetime");
        await worker.StopAsync();Check(worker.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopped.IsCancellationRequested,"worker shuts down gracefully on its own stop signal");
    }
}
