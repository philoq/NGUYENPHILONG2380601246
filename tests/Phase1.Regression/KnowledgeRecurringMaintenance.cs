using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRecurringMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "verify" or "sql-guards"))throw new ArgumentException("Unknown recurring maintenance mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalMaintenance"))}};var access=new CatalogAccess(http,config);access.RequireEditor();
        if(KgRecurringOptions.Read(config).Enabled)throw new InvalidOperationException("Maintenance requires recurring collection to remain disabled.");
        var dir="docs/evidence/kg642-scheduler-20261111";Directory.CreateDirectory(dir);
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(d=>d.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(d=>d.Id).Select(d=>new{d.Id,d.ContentHash}).ToArrayAsync(),Jobs=await kg.IngestionJobs.AsNoTracking().OrderBy(j=>j.Id).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();
        if(pending.Any(x=>x!="20261111110000_KgRecurringOperations"))throw new Exception("Unrelated KG migrations pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        if(mode=="sql-guards")
        {
            if(pending.Length>0)throw new InvalidOperationException("Apply the reviewed KG schema before guard checks.");
            var source=await kg.Sources.AsNoTracking().SingleAsync(s=>s.SourceKey==WikidataClient.SourceKey);
            var policy=await kg.Policies.AsNoTracking().Where(p=>p.SourceId==source.Id).OrderByDescending(p=>p.RecordedAt).FirstAsync();
            if(await kg.IngestionJobs.AnyAsync(j=>j.SourceId==source.Id && j.ScopeCode==WikidataClient.Scope && j.CompletedAt==null))throw new InvalidOperationException("Active job present; do not interfere with it.");
            var probe="kg642-probe-"+Guid.NewGuid().ToString("N");
            await using(var tx=await kg.Database.BeginTransactionAsync())
            {
                await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WikidataSubmit',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Submit lock unavailable.',1;");
                await using(var rival=new SqlConnection(connection))
                {
                    await rival.OpenAsync();await using var rivalTx=(SqlTransaction)await rival.BeginTransactionAsync();await using var command=rival.CreateCommand();command.Transaction=rivalTx;
                    command.CommandText="DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WikidataSubmit',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=0; SELECT @r;";
                    if(Convert.ToInt32(await command.ExecuteScalarAsync())>=0)throw new Exception("Second SQL connection unexpectedly acquired the submit lock.");await rivalTx.RollbackAsync();
                }
                var run=new KgImportRun{Kind="wikidata_collection",ContractVersion=KgOntology.Default.Version,ActorKey="test:kg642-rollback-only",StartedAt=DateTime.UtcNow};
                KgIngestionJob Job()=>new(){SourceId=source.Id,PolicyId=policy.Id,ImportRunId=run.Id,RequestedBy=1,ScopeCode=WikidataClient.Scope,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow,ManifestJson="[]"};
                kg.AddRange(run,Job(),new KgScheduleState{Key=probe,LastTickAt=DateTime.UtcNow,NextDueAt=DateTime.UtcNow.AddDays(1),ConfigurationHash=new string('0',64)},new KgWorkerState{Key=probe,InstanceId=Guid.NewGuid().ToString("N"),LastHeartbeatAt=DateTime.UtcNow});await kg.SaveChangesAsync();
                if(!await kg.ScheduleStates.AsNoTracking().AnyAsync(s=>s.Key==probe) || !await kg.WorkerStates.AsNoTracking().AnyAsync(s=>s.Key==probe))throw new Exception("Checkpoint/heartbeat SQL roundtrip failed.");
                kg.IngestionJobs.Add(Job());var duplicateRejected=false;
                try{await kg.SaveChangesAsync();}catch(DbUpdateException ex)when(ex.InnerException is SqlException sql && sql.Number is 2601 or 2627){duplicateRejected=true;}
                if(!duplicateRejected)throw new Exception("Active source/scope uniqueness was not enforced.");
                await tx.RollbackAsync();kg.ChangeTracker.Clear();
            }
            if(await kg.ScheduleStates.AnyAsync(s=>s.Key==probe) || await kg.WorkerStates.AnyAsync(s=>s.Key==probe))throw new Exception("SQL probe was not rolled back.");
            Console.WriteLine("PASS separate-connection submit lock, active-job uniqueness and checkpoint/heartbeat SQL roundtrip; all probe rows rolled back.");
        }
        if(mode!="schema-preview")
        {
            var count=await kg.IngestionJobs.CountAsync();var result=await new KgRecurringSchedule(kg,db,config).Tick();
            if(result.Outcome!="disabled" || count!=await kg.IngestionJobs.CountAsync())throw new Exception("Disabled schedule created work");
        }
        var after=await Protected();if(before!=after)throw new Exception("Protected production data changed");
        var report=new{Mode=mode,PendingBefore=pending,RecurringEnabled=false,ExistingDataUnchanged=true,Before=before,After=after};
        await File.WriteAllTextAsync(dir+"/"+mode+".json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
