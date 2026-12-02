using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgScheduleState
{
    public string Key { get; set; }="wikidata-dalat-v1";
    public DateTime LastTickAt { get; set; }
    public DateTime? LastEnqueuedAt { get; set; }
    public DateTime? LastSuccessAt { get; set; }
    public DateTime NextDueAt { get; set; }
    public Guid? LastJobId { get; set; }
    public string? Cursor { get; set; }
    public string Outcome { get; set; }="not_run";
    public string? LastBlockCode { get; set; }
    public string ConfigurationHash { get; set; }="";
    public string Revision { get; set; }=Guid.NewGuid().ToString("N");
}
public sealed class KgWorkerState
{
    public string Key { get; set; }="wikidata-collector";
    public string InstanceId { get; set; }="";
    public DateTime LastHeartbeatAt { get; set; }
    public DateTime? LastCycleCompletedAt { get; set; }
    public string Outcome { get; set; }="unknown";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgScheduleState> ScheduleStates=>Set<KgScheduleState>();
    public DbSet<KgWorkerState> WorkerStates=>Set<KgWorkerState>();
    private static void ConfigureRecurring(ModelBuilder m)
    {
        m.Entity<KgScheduleState>(b=>{b.ToTable("KgScheduleStates");b.HasKey(x=>x.Key);b.Property(x=>x.Key).HasMaxLength(60);
            b.Property(x=>x.Cursor).HasMaxLength(30);b.Property(x=>x.Outcome).HasMaxLength(60);b.Property(x=>x.LastBlockCode).HasMaxLength(60);b.Property(x=>x.ConfigurationHash).HasMaxLength(64);b.Property(x=>x.Revision).HasMaxLength(32).IsConcurrencyToken();});
        m.Entity<KgWorkerState>(b=>{b.ToTable("KgWorkerStates");b.HasKey(x=>x.Key);b.Property(x=>x.Key).HasMaxLength(60);b.Property(x=>x.InstanceId).HasMaxLength(32);b.Property(x=>x.Outcome).HasMaxLength(60);});
    }
}
public sealed record KgRecurringOptions(bool Enabled,int IntervalMinutes,int BatchSize,int EditorUserId,string Scope,string? Error)
{
    public static KgRecurringOptions Read(IConfiguration config)
    {
        var section=config.GetSection("KnowledgeGraph:Recurring");
        static int Number(string? value,int fallback)=>value==null?fallback:int.TryParse(value,out var n)?n:-1;
        var enabled=bool.TryParse(section["Enabled"],out var flag) && flag;
        var interval=Number(section["IntervalMinutes"],1440);var size=Number(section["BatchSize"],20);var actor=Number(section["EditorUserId"],0);
        var scope=section["Scope"]??WikidataClient.Scope;
        var error=section["Enabled"]!=null && !bool.TryParse(section["Enabled"],out _)?"invalid_configuration":
            interval is <60 or >43200 || size is <1 or >30 || scope!=WikidataClient.Scope || enabled && actor<=0?"invalid_configuration":null;
        return new(enabled,interval,size,actor,scope,error);
    }
}
public sealed record KgRecurringResult(string Outcome,Guid? JobId=null,int Items=0);

public sealed class KgRecurringSchedule(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,IConfiguration config,TimeProvider? clock=null)
{
    public const string Key="wikidata-dalat-v1";
    public const string ActorPrefix="service:kg642:v1:";
    // SQL uses the same distributed submit lock as manual collection. This gate also serializes in-memory tests.
    private static readonly SemaphoreSlim Gate=new(1,1);
    public async Task<KgRecurringResult> Tick(CancellationToken ct=default)
    {
        var options=KgRecurringOptions.Read(config);
        if(!options.Enabled)return new(options.Error??"disabled");
        if(!config.GetValue<bool>("KnowledgeGraph:IngestionEnabled"))return new("collector_disabled");
        await Gate.WaitAsync(ct);
        try{return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WikidataSubmit',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Collection submit busy.',1;",ct);
            var now=(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
            var state=await kg.ScheduleStates.SingleOrDefaultAsync(s=>s.Key==Key,ct);
            if(state==null){state=new(){Key=Key,NextDueAt=now};kg.ScheduleStates.Add(state);}
            state.LastTickAt=now;
            if(state.LastJobId.HasValue)
            {
                var previous=await kg.IngestionJobs.AsNoTracking().SingleOrDefaultAsync(j=>j.Id==state.LastJobId,ct);
                if(previous?.Status=="completed" && previous.CompletedAt.HasValue && (!state.LastSuccessAt.HasValue || previous.CompletedAt>state.LastSuccessAt))state.LastSuccessAt=previous.CompletedAt;
            }
            async Task<KgRecurringResult> Finish(string outcome,Guid? job=null,int items=0,bool defer=false)
            {
                state.Outcome=outcome;state.Revision=Guid.NewGuid().ToString("N");if(defer){state.NextDueAt=now.AddMinutes(15);state.LastBlockCode=outcome;}
                if(outcome is "enqueued" or "configuration_changed_deferred")state.LastBlockCode=null;
                await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);return new(outcome,job,items);
            }
            if(options.Error!=null)return await Finish(options.Error,defer:true);
            var fingerprint=KgOntology.Hash(JsonSerializer.Serialize(new{options.IntervalMinutes,options.BatchSize,options.EditorUserId,options.Scope,Parser=WikidataParser.Version}));
            if(state.ConfigurationHash!="" && state.ConfigurationHash!=fingerprint)
            {state.ConfigurationHash=fingerprint;state.NextDueAt=now.AddMinutes(options.IntervalMinutes);return await Finish("configuration_changed_deferred");}
            state.ConfigurationHash=fingerprint;
            if(state.NextDueAt>now)return await Finish("not_due");
            var actorAllowed=config.GetSection("Catalog:EditorUserIds").GetChildren().Any(v=>int.TryParse(v.Value,out var id) && id==options.EditorUserId) && await db.Users.AnyAsync(u=>u.UserId==options.EditorUserId,ct);
            if(!actorAllowed)return await Finish("authority_unavailable",defer:true);
            var userAgent=config["KnowledgeGraph:Wikidata:UserAgent"];
            if(string.IsNullOrWhiteSpace(userAgent) || userAgent.Length>300 || !userAgent.Contains("https://",StringComparison.Ordinal))return await Finish("source_configuration_invalid",defer:true);
            var source=await kg.Sources.AsNoTracking().SingleOrDefaultAsync(s=>s.SourceKey==WikidataClient.SourceKey,ct);
            if(source==null)return await Finish("source_unavailable",defer:true);
            var policies=await kg.Policies.AsNoTracking().Where(p=>p.SourceId==source.Id).OrderByDescending(p=>p.RecordedAt).Take(2).ToArrayAsync(ct);
            if(policies.Length==0 || policies.Length>1 && policies[0].RecordedAt==policies[1].RecordedAt || policies[0].RecordedAt>now ||
                policies[0].Version!=WikidataClient.PolicyVersion || policies[0].Status!="approved" || !policies[0].AllowFetch || !policies[0].AllowStoreMetadata || !policies[0].AllowStoreContent || !policies[0].AllowDisplay || policies[0].ExpiresAt<=now)
                return await Finish("policy_unavailable",defer:true);
            var active=await kg.IngestionJobs.AsNoTracking().SingleOrDefaultAsync(j=>j.SourceId==source.Id && j.ScopeCode==WikidataClient.Scope && j.CompletedAt==null,ct);
            if(active!=null){state.NextDueAt=now.AddMinutes(1);return await Finish("active_job",active.Id);}
            var links=await kg.SourceLinks.AsNoTracking().Where(l=>l.SourceId==source.Id && l.State=="active" && l.ScopeCode==WikidataClient.Scope).OrderBy(l=>l.ExternalId).Take(1001).ToArrayAsync(ct);
            if(links.Length>1000)return await Finish("scope_limit",defer:true);
            var catalogIds=links.Select(l=>l.CatalogId).ToArray();
            var approved=await db.LocationCatalogEntries.AsNoTracking().Where(c=>catalogIds.Contains(c.Id) && c.Status=="approved" && c.IsActive && c.CityKey=="dalat").Select(c=>c.Id).ToArrayAsync(ct);
            var ids=links.Where(l=>approved.Contains(l.CatalogId) && WikidataClient.IsQid(l.ExternalId)).Select(l=>l.ExternalId).Distinct().Order(StringComparer.Ordinal).ToArray();
            var batch=ids.Where(id=>state.Cursor==null || string.CompareOrdinal(id,state.Cursor)>0).Take(options.BatchSize).ToArray();
            if(batch.Length==0)batch=ids.Take(options.BatchSize).ToArray();
            if(batch.Length==0)return await Finish("no_eligible_links",defer:true);
            // Recheck the enable/authority grant before creating durable work. No policy or source is created here.
            if(KgRecurringOptions.Read(config)!=options || !config.GetValue<bool>("KnowledgeGraph:IngestionEnabled") ||
                !config.GetSection("Catalog:EditorUserIds").GetChildren().Any(v=>int.TryParse(v.Value,out var id) && id==options.EditorUserId))return await Finish("configuration_changed_requires_review",defer:true);
            var run=new KgImportRun{Kind="wikidata_collection",ContractVersion=KgOntology.Default.Version,ActorKey=ActorPrefix+options.EditorUserId+":"+fingerprint,StartedAt=now};
            var job=new KgIngestionJob{SourceId=source.Id,PolicyId=policies[0].Id,ImportRunId=run.Id,RequestedBy=options.EditorUserId,ScopeCode=WikidataClient.Scope,Limit=batch.Length,ParserVersion=WikidataParser.Version,
                ManifestJson=JsonSerializer.Serialize(batch),CreatedAt=now,UpdatedAt=now};
            kg.AddRange(run,job);foreach(var (id,index) in batch.Select((id,index)=>(id,index)))kg.IngestionItems.Add(new(){JobId=job.Id,ExternalId=id,Sequence=index});
            state.LastJobId=job.Id;state.LastEnqueuedAt=now;state.NextDueAt=now.AddMinutes(options.IntervalMinutes);state.Cursor=batch[^1];
            return await Finish("enqueued",job.Id,batch.Length);
        });}finally{Gate.Release();}
    }
    public async Task Heartbeat(string instanceId,string outcome,CancellationToken ct=default)
    {
        await Gate.WaitAsync(ct);
        try{await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();
            await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:WorkerHeartbeat',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Heartbeat busy.',1;",ct);
            var state=await kg.WorkerStates.SingleOrDefaultAsync(s=>s.Key=="wikidata-collector",ct);if(state==null){state=new();kg.WorkerStates.Add(state);}
            state.InstanceId=instanceId;state.LastHeartbeatAt=(clock??TimeProvider.System).GetUtcNow().UtcDateTime;state.Outcome=outcome=="cycle_ok"?"cycle_ok":"cycle_error";
            if(outcome=="cycle_ok")state.LastCycleCompletedAt=state.LastHeartbeatAt;
            await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        });}finally{Gate.Release();}
    }
}
