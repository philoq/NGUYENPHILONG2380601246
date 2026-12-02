using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

internal static class AddressScheduleChecks
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
    sealed class Clock:TimeProvider{public DateTimeOffset Now=new(2026,11,15,0,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Batch:IKgAddressScheduleBatch
    {
        public int Calls;public bool Fail;public TaskCompletionSource? Hold;public TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<KgAddressBatchResult> Execute(KgAddressScheduleOptions options,CancellationToken ct)
        {Calls++;Started.TrySetResult();if(Hold!=null)await Hold.Task.WaitAsync(ct);if(Fail)throw new InvalidOperationException("not persisted");return new(options.BatchSize,options.ApplyEligibleFills?1:0,0);}
    }
    public static async Task Run()
    {
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).AddInMemoryCollection(new Dictionary<string,string?>{
            ["Catalog:EditorUserIds:0"]="1",["KnowledgeGraph:AddressDiscovery:Schedule:Enabled"]="false"}).Build();
        var prefix="KnowledgeGraph:AddressDiscovery:Schedule:";
        Check(!KgAddressScheduleOptions.Read(config).Enabled,"schedule defaults to off");
        config[prefix+"BatchSize"]="4";Check(KgAddressScheduleOptions.Read(config).Error!=null,"reject batches exceeding three");config[prefix+"BatchSize"]="3";
        config[prefix+"IntervalMinutes"]="1";Check(KgAddressScheduleOptions.Read(config).Error!=null,"reject unbounded polling interval");config[prefix+"IntervalMinutes"]="15";
        config[prefix+"Enabled"]="wrong";Check(KgAddressScheduleOptions.Read(config).Error!=null,"invalid boolean cannot silently enable schedule");config[prefix+"Enabled"]="false";
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var clock=new Clock();var batch=new Batch();var schedule=new KgAddressSchedule(kg,db,config,batch,clock);
        Check(await schedule.Tick()=="disabled"&&batch.Calls==0&&!await kg.ScheduleStates.AnyAsync(),"disabled ticks do not write or process");
        config[prefix+"Enabled"]="true";
        Check(await schedule.Tick()=="authority_unavailable"&&batch.Calls==0,"missing actor blocks work");
        db.Users.Add(new(){UserId=1,Username="fixture",Email="test@example.test",PasswordHash="unused"});await db.SaveChangesAsync();clock.Now=clock.Now.AddMinutes(15);
        Check(await schedule.Tick()=="completed"&&batch.Calls==1,"authorized due tick runs bounded batch");
        var state=await kg.ScheduleStates.AsNoTracking().SingleAsync();
        Check(state.Cursor=="3/1/0"&&state.LastSuccessAt==clock.Now.UtcDateTime,"completion records counts and success timestamp");
        Check(await schedule.Tick()=="not_due"&&batch.Calls==1,"second tick cannot duplicate work");
        var restarted=new KgAddressSchedule(kg,db,config,batch,clock);
        Check(await restarted.Tick()=="not_due"&&batch.Calls==1,"new scheduler instance respects persisted checkpoint");
        clock.Now=clock.Now.AddMinutes(15);batch.Fail=true;
        Check(await schedule.Tick()=="failed","batch failure is checkpointed");state=await kg.ScheduleStates.AsNoTracking().SingleAsync();
        Check(state.LastBlockCode==nameof(InvalidOperationException)&&state.NextDueAt==clock.Now.AddMinutes(5).UtcDateTime,"failure stores safe code and five-minute backoff");
        Check(await restarted.Tick()=="not_due"&&batch.Calls==2,"backoff survives restart");
        clock.Now=clock.Now.AddMinutes(5);batch.Fail=false;batch.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);batch.Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running=schedule.Tick();await batch.Started.Task;
        Check(await restarted.Tick()=="busy","concurrent ticks do not overlap");
        state=await kg.ScheduleStates.AsNoTracking().SingleAsync();Check(state.Outcome=="running"&&state.NextDueAt>clock.Now.UtcDateTime,"recovery checkpoint precedes side effects");
        batch.Hold.SetResult();Check(await running=="completed","held batch completes once");batch.Hold=null;
        clock.Now=clock.Now.AddMinutes(15);config[prefix+"ApplyEligibleFills"]="false";
        Check(await restarted.Tick()=="completed"&&(await kg.ScheduleStates.AsNoTracking().SingleAsync()).Cursor=="3/0/0","collection-only switch prevents fill invocation");
        clock.Now=clock.Now.AddMinutes(15);batch.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);batch.Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        using(var cancellation=new CancellationTokenSource())
        {
            var interrupted=restarted.Tick(cancellation.Token);await batch.Started.Task;cancellation.Cancel();
            try{await interrupted;throw new Exception("Cancellation was ignored");}catch(OperationCanceledException){}
        }
        Check((await kg.ScheduleStates.AsNoTracking().SingleAsync()).Outcome=="running","interrupted work retains recovery checkpoint");
        batch.Hold=null;Check(await schedule.Tick()=="not_due","interruption does not cause an immediate duplicate");
        clock.Now=clock.Now.AddMinutes(5);Check(await schedule.Tick()=="completed","interrupted batch can resume after recovery interval");
        clock.Now=clock.Now.AddMinutes(15);config["Catalog:EditorUserIds:0"]="9";var calls=batch.Calls;
        Check(await restarted.Tick()=="authority_unavailable"&&batch.Calls==calls,"revoked grant blocks later cycles");
        config["KnowledgeGraph:AddressDiscovery:Enabled"]="false";Check(await restarted.Tick()=="discovery_disabled","source discovery kill switch is respected");
        Check(!await db.Itineraries.AnyAsync()&&!await db.LocationCatalogEntries.AnyAsync(),"scheduler orchestration does not create trips or catalog records");
    }
}
