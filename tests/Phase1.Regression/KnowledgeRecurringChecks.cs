using System.Security.Claims;
using System.Text.Json;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRecurringChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static async Task Run()
    {
        var settings=new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:IngestionEnabled","true"},{"KnowledgeGraph:Recurring:Enabled","false"},{"KnowledgeGraph:Recurring:EditorUserId","1"},
            {"KnowledgeGraph:Recurring:IntervalMinutes","60"},{"KnowledgeGraph:Recurring:BatchSize","2"},{"KnowledgeGraph:Wikidata:UserAgent","TravelPlannerKGBot/0.2 (https://example.org/test-contact)"}};
        var config=new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var clock=new MutableClock(DateTimeOffset.UtcNow);var scheduler=new KgRecurringSchedule(kg,db,config,clock);
        Check((await scheduler.Tick()).Outcome=="disabled" && !await kg.ScheduleStates.AnyAsync() && !await kg.IngestionJobs.AnyAsync(),"default-off scheduler does not create checkpoints, jobs or sources");
        var source=new KgSource{SourceKey=WikidataClient.SourceKey};var policy=new KgSourcePolicy{SourceId=source.Id,Version=WikidataClient.PolicyVersion,Status="approved",RecordedAt=clock.Now.AddHours(-1).UtcDateTime,AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true};kg.AddRange(source,policy);
        db.Users.Add(new(){UserId=1,Username="scheduler-editor",Email="synthetic@example.org",PasswordHash="unused"});
        for(var i=1;i<=4;i++)
        {
            db.Locations.Add(new(){LocationId=i,Name="Synthetic place "+i});db.LocationCatalogEntries.Add(new(){Id=i,LocationId=i,Status=i==4?"pending":"approved",IsActive=true,CityKey="dalat",Revision="r1"});
            kg.SourceLinks.Add(new(){SourceId=source.Id,ExternalId="Q"+i,CatalogId=i,State="active",ScopeCode=WikidataClient.Scope,EntityType="Place",ReceiptAuditId=i});
        }
        await db.SaveChangesAsync();await kg.SaveChangesAsync();
        config["KnowledgeGraph:Recurring:Enabled"]="true";config["KnowledgeGraph:Recurring:IntervalMinutes"]="59";
        Check((await scheduler.Tick()).Outcome=="invalid_configuration" && !await kg.IngestionJobs.AnyAsync(),"interval below one hour cannot enqueue source work");
        config["KnowledgeGraph:Recurring:IntervalMinutes"]="60";clock.Now=clock.Now.AddMinutes(16);
        var first=await scheduler.Tick();Check(first.Outcome=="enqueued" && first.Items==2,"enabled schedule queues a bounded explicit manifest only from approved linked catalog entries");
        var job=await kg.IngestionJobs.AsNoTracking().SingleAsync();var firstIds=await kg.IngestionItems.Where(i=>i.JobId==job.Id).OrderBy(i=>i.Sequence).Select(i=>i.ExternalId).ToArrayAsync();
        Check(firstIds.SequenceEqual(new[]{"Q1","Q2"}) && job.DiscoveryVersionId==null && job.ManifestJson!=null,"scheduled jobs skip discovery and preserve deterministic manifest checkpoints");
        var httpActor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var core=new KnowledgeGraphService(kg,db,new CatalogAccess(httpActor,config),KgOntology.Default);await core.InitializeContract(default);var q2Requests=0;var sourceCalls=0;
        using var client=new HttpClient(new Handler(request=>{
            sourceCalls++;Check(request.RequestUri!.Host=="www.wikidata.org","scheduled worker fetches fixed entity endpoints, never discovery");var id=request.RequestUri.Query.Split("&ids=")[1];
            if(id=="Q3")throw new HttpRequestException("Synthetic offline source");
            if(id=="Q2" && q2Requests++==0){var limited=new HttpResponseMessage(HttpStatusCode.TooManyRequests);limited.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));return limited;}
            var body=JsonSerializer.Serialize(new{entities=new Dictionary<string,object>{[id]=new{id,lastrevid=1,labels=new{vi=new{language="vi",value="Synthetic "+id}},claims=new Dictionary<string,object>{
                ["P31"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{id="Q199451"}}}}},
                ["P625"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{latitude=11.94,longitude=108.44,globe="http://www.wikidata.org/entity/Q2",precision=.0001}}}}},
                ["P969"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value="Synthetic address"}}}}}}}});
            return new(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};}));
        var collector=new KgIngestionService(kg,core,new CatalogAccess(httpActor,config),new WikidataClient(client,config),config);
        await collector.ExecuteNext(default);await collector.ExecuteNext(default);
        Check(sourceCalls==2 && await kg.StagedEntities.CountAsync()==1 && (await kg.IngestionJobs.AsNoTracking().SingleAsync()).Status=="retry_wait","scheduled manifest resumes through existing ingestion engine and persists HTTP 429 backoff without publication");
        var restart=new KgRecurringSchedule(kg,db,config,clock);var concurrent=await Task.WhenAll(scheduler.Tick(),restart.Tick());
        Check(concurrent.All(r=>r.Outcome=="not_due") && await kg.IngestionJobs.CountAsync()==1,"restart and repeated ticks preserve next-due time without duplicate active jobs");
        clock.Now=clock.Now.AddMinutes(61);job=await kg.IngestionJobs.AsNoTracking().SingleAsync();
        var retry=job.NextAttemptAt;Check((await scheduler.Tick()).Outcome=="active_job" && (await kg.IngestionJobs.AsNoTracking().SingleAsync()).NextAttemptAt==retry,"scheduler does not override a collecting job's Retry-After or checkpoint");
        job=await kg.IngestionJobs.SingleAsync();job.NextAttemptAt=DateTime.UtcNow.AddSeconds(-1);await kg.SaveChangesAsync();await collector.ExecuteNext(default);await collector.ExecuteNext(default);
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync()).Status=="completed" && await kg.StagedEntities.CountAsync()==2 && sourceCalls==3,"resumed scheduled job finishes remaining item without repeating its completed item");clock.Now=clock.Now.AddMinutes(2);
        var second=await scheduler.Tick();Check(second.Outcome=="enqueued" && second.Items==1 && await kg.IngestionItems.AnyAsync(i=>i.JobId==second.JobId && i.ExternalId=="Q3"),"persisted cursor rotates to remaining linked IDs instead of repeatedly updating the first batch");
        Check((await kg.ScheduleStates.AsNoTracking().SingleAsync()).LastSuccessAt!=null,"success timestamp requires an actual completed job, not merely enqueueing");
        await collector.ExecuteNext(default);
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync(j=>j.Id==second.JobId)).Status=="retry_wait" && await kg.StagedEntities.CountAsync()==2,"offline source saves network-error backoff without losing previous staged data");
        for(var retryNumber=0;retryNumber<2;retryNumber++){var retryJob=await kg.IngestionJobs.SingleAsync(j=>j.Id==second.JobId);retryJob.NextAttemptAt=DateTime.UtcNow.AddSeconds(-1);await kg.SaveChangesAsync();await collector.ExecuteNext(default);}
        await collector.ExecuteNext(default);
        Check((await kg.IngestionJobs.AsNoTracking().SingleAsync(j=>j.Id==second.JobId)).Status=="completed_with_errors" && await kg.IngestionItems.AnyAsync(i=>i.JobId==second.JobId && i.Attempts==3 && i.ErrorCode=="network_error"),"network failures exhaust a bounded retry budget and finish with errors rather than fake success");
        var success=(await kg.ScheduleStates.AsNoTracking().SingleAsync()).LastSuccessAt;clock.Now=clock.Now.AddMinutes(61);config["KnowledgeGraph:Recurring:BatchSize"]="1";
        Check((await scheduler.Tick()).Outcome=="configuration_changed_deferred" && await kg.IngestionJobs.CountAsync()==2,"configuration changes wait a full new interval rather than immediately fetching");
        Check((await kg.ScheduleStates.AsNoTracking().SingleAsync()).LastSuccessAt==success,"completed-with-errors never advances last-success time");
        clock.Now=clock.Now.AddMinutes(61);config["Catalog:EditorUserIds:0"]="2";
        Check((await scheduler.Tick()).Outcome=="authority_unavailable" && await kg.IngestionJobs.CountAsync()==2,"revoked delegated editor authority blocks new scheduled jobs");
        config["Catalog:EditorUserIds:0"]="1";clock.Now=clock.Now.AddMinutes(16);
        kg.Policies.Add(new(){SourceId=source.Id,Version="revoked",Status="revoked",RecordedAt=clock.Now.AddMinutes(-1).UtcDateTime});await kg.SaveChangesAsync();
        Check((await scheduler.Tick()).Outcome=="policy_unavailable" && await kg.IngestionJobs.CountAsync()==2,"newer revoked policy cannot be bypassed by old source permissions");
        await scheduler.Heartbeat(Guid.NewGuid().ToString("N"),"cycle_ok");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var access=new CatalogAccess(http,config);var observed=await new KgOperations(kg,db,access,config,clock).Read();
        Check(observed.Worker!.Status=="recent" && observed.Recurring!.LastSuccessAt!=null,"operations distinguishes recent worker heartbeat from successful source job");
        clock.Now=clock.Now.AddMinutes(3);Check((await new KgOperations(kg,db,access,config,clock).Read()).Worker!.Status=="stale","missing heartbeat becomes stale without inventing a successful cycle");
        config["KnowledgeGraph:Recurring:Enabled"]="false";var before=await kg.IngestionJobs.CountAsync();Check((await scheduler.Tick()).Outcome=="disabled" && await kg.IngestionJobs.CountAsync()==before,"turning the schedule off stops new jobs");
        Check(await kg.Assertions.CountAsync()==0 && await db.PlanSnapshots.CountAsync()==0 && await db.Itineraries.CountAsync()==0 && await db.LocationCatalogEntries.CountAsync()==4,"scheduler cannot publish knowledge, change the catalog or rewrite trips and snapshots");
        await KnowledgeIngestionChecks.RunAsync();
    }
    sealed class MutableClock(DateTimeOffset now):TimeProvider{public DateTimeOffset Now=now;public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> response):HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)=>Task.FromResult(response(request));}
}
