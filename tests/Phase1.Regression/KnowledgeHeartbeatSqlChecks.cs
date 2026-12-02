using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

internal static class KnowledgeHeartbeatSqlChecks
{
    public static async Task Run()
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        var options=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,sql=>sql.EnableRetryOnFailure()).Options;
        await using var modelContext=new KnowledgeGraphDbContext(options);
        var model=new ModelBuilder(modelContext.GetService<IConventionSetBuilder>().CreateConventionSet());
        model.Entity<KgWorkerState>(b=>{b.ToTable("#KgHeartbeatProbe");b.HasKey(s=>s.Key);b.Property(s=>s.Key).HasMaxLength(60);b.Property(s=>s.InstanceId).HasMaxLength(32);b.Property(s=>s.Outcome).HasMaxLength(60);});
        foreach(var entity in model.Model.GetEntityTypes().Where(e=>e.ClrType!=typeof(KgWorkerState)).ToArray())model.Ignore(entity.ClrType);
        var probeOptions=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,sql=>sql.EnableRetryOnFailure()).UseModel(model.FinalizeModel()).Options;
        await using var kg=new KnowledgeGraphDbContext(probeOptions);await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new Exception("Unexpected test target");
        await kg.Database.OpenConnectionAsync();
        // A connection-local temporary table proves the production retry configuration without writing a fake live heartbeat.
        await kg.Database.ExecuteSqlRawAsync("CREATE TABLE #KgHeartbeatProbe ([Key] nvarchar(60) NOT NULL PRIMARY KEY, InstanceId nvarchar(32) NOT NULL, LastHeartbeatAt datetime2 NOT NULL, LastCycleCompletedAt datetime2 NULL, Outcome nvarchar(60) NOT NULL);");
        var service=new KgRecurringSchedule(kg,db,config);var instance=Guid.NewGuid().ToString("N");
        try
        {
            await service.Heartbeat(instance,"cycle_ok");
            var first=await kg.WorkerStates.AsNoTracking().SingleAsync();
            await service.Heartbeat(instance,"cycle_error");
            var error=await kg.WorkerStates.AsNoTracking().SingleAsync();
            if(error.Outcome!="cycle_error" || error.LastCycleCompletedAt!=first.LastCycleCompletedAt || error.InstanceId!=instance)throw new Exception("Heartbeat update lost success/error separation");
            await service.Heartbeat(instance,"cycle_ok");
            if(await kg.WorkerStates.CountAsync()!=1 || (await kg.WorkerStates.AsNoTracking().SingleAsync()).Outcome!="cycle_ok")throw new Exception("Heartbeat upsert failed");
            Console.WriteLine("PASS SQL EnableRetryOnFailure: heartbeat insert, repeated updates and error/recovery preserve one checkpoint; production heartbeat table untouched.");
        }
        finally{await kg.Database.CloseConnectionAsync();}
    }
}
