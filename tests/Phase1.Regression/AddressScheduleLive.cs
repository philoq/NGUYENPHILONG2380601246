using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

internal static class AddressScheduleLive
{
    public static async Task Run()
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string,string?>{["KnowledgeGraph:AddressDiscovery:Schedule:Enabled"]="true"}).Build();
        var services=new ServiceCollection();services.AddSingleton<IConfiguration>(config);services.AddLogging();services.ConfigureDatabase(config);services.AddApplicationServices();
        await using var provider=services.BuildServiceProvider();
        async Task<string> Protected()
        {
            using var scope=provider.CreateScope();var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new Exception("Wrong database");
            return KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),
                Trips=await db.Itineraries.AsNoTracking().OrderBy(e=>e.ItineraryId).ToArrayAsync(),Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(e=>e.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync()}));
        }
        var before=await Protected();object firstStatus;string first;
        using(var scope=provider.CreateScope())
        {
            var service=scope.ServiceProvider.GetRequiredService<KgAddressSchedule>();first=await service.Tick();firstStatus=await service.Status();
        }
        object secondStatus;string second;
        using(var scope=provider.CreateScope())
        {
            var service=scope.ServiceProvider.GetRequiredService<KgAddressSchedule>();second=await service.Tick();secondStatus=await service.Status();
        }
        // A distinct SQL session simulates another host owning the scheduler lock.
        string contended;
        using(var holder=provider.CreateScope())
        {
            var kg=holder.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();await kg.Database.OpenConnectionAsync();
            try
            {
                await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:AddressSchedule',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0; IF @r<0 THROW 51000,'Test lock unavailable',1;");
                using var scope=provider.CreateScope();contended=await scope.ServiceProvider.GetRequiredService<KgAddressSchedule>().Tick();
            }
            finally
            {
                await kg.Database.ExecuteSqlRawAsync("EXEC sys.sp_releaseapplock @Resource=N'TravelPlanner:KG:AddressSchedule',@LockOwner=N'Session';");await kg.Database.CloseConnectionAsync();
            }
        }
        if(contended!="busy")throw new Exception("Distributed SQL exclusion failed");
        var after=await Protected();if(before!=after)throw new Exception("Protected SQL data changed");
        if(first is not ("completed" or "completed_with_holds" or "not_due")||second!="not_due")throw new Exception("Schedule did not complete/checkpoint: "+first+"/"+second);
        var dir="docs/evidence/kg6523-address-schedule-20261115";Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(dir+"/live-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ")+".json",JsonSerializer.Serialize(new{First=first,Second=second,Contended=contended,FirstStatus=firstStatus,SecondStatus=secondStatus,ProtectedDataUnchanged=true,Before=before,After=after},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{First=first,Second=second,Contended=contended,ProtectedDataUnchanged=true}));
    }
}
