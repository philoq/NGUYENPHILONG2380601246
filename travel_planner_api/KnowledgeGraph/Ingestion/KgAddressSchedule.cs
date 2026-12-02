using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgAddressScheduleOptions(bool Enabled,int IntervalMinutes,int BatchSize,int EditorUserId,bool ApplyEligibleFills,string? Error)
{
    public static KgAddressScheduleOptions Read(IConfiguration config)
    {
        var s=config.GetSection("KnowledgeGraph:AddressDiscovery:Schedule");
        int Number(string key,int fallback)=>s[key]==null?fallback:int.TryParse(s[key],out var n)?n:-1;
        bool Flag(string key,bool fallback)=>s[key]==null?fallback:bool.TryParse(s[key],out var v)&&v;
        var interval=Number("IntervalMinutes",15);var size=Number("BatchSize",3);var actor=Number("EditorUserId",0);var enabled=Flag("Enabled",false);
        var invalid=new[]{"Enabled","ApplyEligibleFills"}.Any(k=>s[k]!=null&&!bool.TryParse(s[k],out _)) || interval is <5 or >1440 || size is <1 or >3 || enabled&&actor<=0;
        return new(enabled,interval,size,actor,Flag("ApplyEligibleFills",false),invalid?"invalid_configuration":null);
    }
}

// Uses a separate SQL session from discovery/fill services, which manage their own connection locks.
public sealed record KgAddressBatchResult(int Processed,int Filled,int Skipped);
public interface IKgAddressScheduleBatch { Task<KgAddressBatchResult> Execute(KgAddressScheduleOptions options,CancellationToken ct); }
public sealed class KgAddressSchedule(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,IConfiguration config,
    IKgAddressScheduleBatch batch,TimeProvider? clock=null,IWebHostEnvironment? environment=null)
{
    public const string Key="address-dalat-v1";
    static readonly SemaphoreSlim Gate=new(1,1);
    DateTime Now=>(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
    public async Task<object> Status(CancellationToken ct=default)
    {
        var options=KgAddressScheduleOptions.Read(config);
        var statusPath = config["KnowledgeGraph:Workers:LauncherStatusPath"];
        if (statusPath == null && environment?.IsDevelopment() == true)
            statusPath = Path.Combine(environment.ContentRootPath, "..", "travel_planner_worker", "runtime", "launcher-status.json");
        var launcher = await KgWorkerMonitor.Read(statusPath, ct);
        KgScheduleState? state = null;
        KgWorkerState[] heartbeats = [];
        var databaseAvailable = true;
        try
        {
            state = await kg.ScheduleStates.AsNoTracking().SingleOrDefaultAsync(s => s.Key == Key, ct);
            heartbeats = await kg.WorkerStates.AsNoTracking()
                .Where(s => s.Key == "address-scheduler" || s.Key == "wikidata-collector").ToArrayAsync(ct);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException or Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException)
        {
            databaseAvailable = false;
        }
        var heartbeat = heartbeats.SingleOrDefault(s => s.Key == "address-scheduler");
        var monitor = KgWorkerMonitor.Describe(launcher, heartbeats, new DateTimeOffset(Now), databaseAvailable);
        return new{Options=options,DiscoveryEnabled=config.GetValue<bool>("KnowledgeGraph:AddressDiscovery:Enabled"),State=state,
            Runtime="standalone_worker",Heartbeat=heartbeat,HeartbeatRecent=heartbeat!=null&&heartbeat.LastHeartbeatAt<=Now&&heartbeat.LastHeartbeatAt>Now.AddMinutes(-2),Monitor=monitor,AutomaticPublication=false,MaxFillRows=10};
    }
    public async Task Heartbeat(string instanceId,string outcome,CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
                if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:AddressHeartbeat',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Heartbeat busy.',1;",ct);
                var state=await kg.WorkerStates.SingleOrDefaultAsync(s=>s.Key=="address-scheduler",ct);
                if(state==null){state=new(){Key="address-scheduler"};kg.WorkerStates.Add(state);}
                state.InstanceId=instanceId;state.LastHeartbeatAt=Now;state.Outcome=outcome=="cycle_ok"?"cycle_ok":"cycle_error";
                if(state.Outcome=="cycle_ok")state.LastCycleCompletedAt=Now;
                await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            });
        }
        finally{Gate.Release();}
    }
    public async Task<string> Tick(CancellationToken ct=default)
    {
        var options=KgAddressScheduleOptions.Read(config);
        if(options.Error!=null)return options.Error;
        if(!options.Enabled)return "disabled";
        if(!config.GetValue<bool>("KnowledgeGraph:AddressDiscovery:Enabled"))return "discovery_disabled";
        if(!await Gate.WaitAsync(0,ct))return "busy";
        bool locked=false;
        try
        {
            if(kg.Database.IsSqlServer())
            {
                await kg.Database.OpenConnectionAsync(ct);
                var connection=kg.Database.GetDbConnection();using var command=connection.CreateCommand();
                command.CommandText="DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:AddressSchedule',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0; SELECT @r;";
                if(Convert.ToInt32(await command.ExecuteScalarAsync(ct))<0)return "busy";
                locked=true;
            }
            kg.ChangeTracker.Clear();var now=Now;
            var state=await kg.ScheduleStates.SingleOrDefaultAsync(s=>s.Key==Key,ct);
            if(state==null){state=new(){Key=Key,NextDueAt=now};kg.ScheduleStates.Add(state);}
            if(state.NextDueAt>now)return "not_due";
            var fingerprint=KgOntology.Hash(JsonSerializer.Serialize(new{options,Registry=new AddressSourceRegistry(config).Read().Hash}));
            async Task<string> Finish(string outcome,int minutes,string? error=null)
            {
                state.LastTickAt=Now;state.Outcome=outcome;state.LastBlockCode=error;state.NextDueAt=Now.AddMinutes(minutes);
                state.ConfigurationHash=fingerprint;state.Revision=Guid.NewGuid().ToString("N");await kg.SaveChangesAsync(ct);return outcome;
            }
            if(!config.GetSection("Catalog:EditorUserIds").GetChildren().Any(v=>int.TryParse(v.Value,out var id)&&id==options.EditorUserId) ||
                !await db.Users.AnyAsync(u=>u.UserId==options.EditorUserId,ct))return await Finish("authority_unavailable",15);
            // Persist recovery checkpoint before any network work. A crash resumes after five minutes;
            // discovery receipts and field decisions remain the source of retry/idempotency truth.
            await Finish("running",5);
            try
            {
                if(KgAddressScheduleOptions.Read(config)!=options)return await Finish("configuration_changed",5);
                var result=await batch.Execute(options,ct);
                state.Cursor=$"{result.Processed}/{result.Filled}/{result.Skipped}";state.LastSuccessAt=Now;
                return await Finish(result.Skipped>0?"completed_with_holds":"completed",options.IntervalMinutes);
            }
            catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
            catch(Exception ex)
            {
                // No source text, URL query, credentials or exception message is persisted.
                return await Finish("failed",5,ex.GetType().Name.Length<=60?ex.GetType().Name:"operation_error");
            }
        }
        finally
        {
            try
            {
                if(kg.Database.IsSqlServer()&&kg.Database.GetDbConnection().State==System.Data.ConnectionState.Open)
                {
                    try{if(locked)await kg.Database.ExecuteSqlRawAsync("EXEC sys.sp_releaseapplock @Resource=N'TravelPlanner:KG:AddressSchedule',@LockOwner=N'Session';",CancellationToken.None);}
                    finally{await kg.Database.CloseConnectionAsync();}
                }
            }
            finally{Gate.Release();}
        }
    }
}

public sealed class KgAddressScheduleBatch(IServiceScopeFactory scopes,IConfiguration config):IKgAddressScheduleBatch
{
    public async Task<KgAddressBatchResult> Execute(KgAddressScheduleOptions options,CancellationToken ct)
    {
        using var scope=scopes.CreateScope();var services=scope.ServiceProvider;
        var accessor=services.GetRequiredService<IHttpContextAccessor>();var previous=accessor.HttpContext;
        try
        {
            accessor.HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier,options.EditorUserId.ToString()),new Claim("kg_actor","address-scheduler")],"KgAddressSchedule"))};
            var result=JsonSerializer.SerializeToElement(await services.GetRequiredService<KgAddressDiscovery>().Run(new(Limit:options.BatchSize),ct));
            var processed=result.GetProperty("Processed").GetInt32();var fills=0;var skipped=0;
            if(options.ApplyEligibleFills && KgAddressScheduleOptions.Read(config)==options)
            {
                var service=services.GetRequiredService<KgQualityAutoFill>();var preview=await service.Preview(ct);
                if(preview.Enabled&&preview.EligibleRows>0)
                {var applied=await service.Apply(new(preview.Token),ct);fills=applied.Receipts.Length;skipped=applied.SkippedCatalogIds.Length;}
            }
            return new(processed,fills,skipped);
        }
        finally{accessor.HttpContext=previous;}
    }
}

public sealed class KgAddressScheduleWorker(IServiceScopeFactory scopes,IConfiguration config,ILogger<KgAddressScheduleWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var instance=Guid.NewGuid().ToString("N");
        while(!ct.IsCancellationRequested)
        {
            try
            {
                if(KgAddressScheduleOptions.Read(config).Enabled)
                {
                    using var scope=scopes.CreateScope();var kg=scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
                    if(!kg.Database.IsRelational()||!(await kg.Database.GetPendingMigrationsAsync(ct)).Any())
                    {
                        var schedule=scope.ServiceProvider.GetRequiredService<KgAddressSchedule>();
                        var outcome=await schedule.Tick(ct);
                        await schedule.Heartbeat(instance,outcome is "completed" or "completed_with_holds" or "not_due" or "busy"?"cycle_ok":"cycle_error",ct);
                    }
                }
            }
            catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogWarning("KG address schedule deferred ({ExceptionType}).",ex.GetType().Name);}
            try{await Task.Delay(TimeSpan.FromSeconds(30),ct);}catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
        }
    }
}
