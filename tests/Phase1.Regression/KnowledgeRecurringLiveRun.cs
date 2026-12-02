using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRecurringLiveRun
{
    const string Dir="docs/evidence/kg642-live-source-20261111";
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    sealed record Target(string ExternalId,int CatalogId,string Name,string Revision);
    sealed record Preview(string Token,string ProtectedBefore,string? StateRevision,Target[] Targets);
    sealed record Receipt(Guid JobId,string Token,string ProtectedBefore,Target[] Targets,DateTimeOffset CreatedAt);
    public static async Task Run(string mode)
    {
        if(mode is not ("preview" or "enqueue" or "status" or "verify"))throw new ArgumentException("Use preview/enqueue/status/verify.");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,sql=>sql.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,sql=>{sql.MigrationsHistoryTable("__KgMigrationsHistory");sql.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor.");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AuthorizedLivePilot"))}},config);access.RequireEditor();
        if(KgRecurringOptions.Read(config).Enabled || !config.GetValue<bool>("KnowledgeGraph:IngestionEnabled"))throw new InvalidOperationException("Live pilot requires collector enabled and recurring configuration disabled.");
        if((await kg.Database.GetPendingMigrationsAsync()).Any())throw new InvalidOperationException("Pending KG schema; do not enqueue.");
        Directory.CreateDirectory(Dir);
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.Revision,c.Status,c.IsActive,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).ToArrayAsync(),
            Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Bindings=await kg.LegacyBindings.AsNoTracking().OrderBy(b=>b.Id).ToArrayAsync(),
            Policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(d=>d.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync()}));
        async Task<Preview> Prepare()
        {
            var now=DateTime.UtcNow;var source=await kg.Sources.AsNoTracking().SingleAsync(s=>s.SourceKey==WikidataClient.SourceKey);
            var policy=await kg.Policies.AsNoTracking().Where(p=>p.SourceId==source.Id).OrderByDescending(p=>p.RecordedAt).Take(2).ToArrayAsync();
            if(policy.Length==0 || policy.Length>1 && policy[0].RecordedAt==policy[1].RecordedAt || policy[0].Version!=WikidataClient.PolicyVersion || policy[0].Status!="approved" || policy[0].ExpiresAt<=now || policy[0].RecordedAt>now || !policy[0].AllowFetch || !policy[0].AllowStoreMetadata || !policy[0].AllowStoreContent || !policy[0].AllowDisplay)throw new Exception("Source policy unavailable.");
            if(await kg.IngestionJobs.AnyAsync(j=>j.SourceId==source.Id && j.ScopeCode==WikidataClient.Scope && j.CompletedAt==null))throw new InvalidOperationException("Another active collection exists; leave it unchanged.");
            var state=await kg.ScheduleStates.AsNoTracking().SingleOrDefaultAsync(s=>s.Key==KgRecurringSchedule.Key);
            if(state?.NextDueAt>now)throw new InvalidOperationException("Stored schedule is not due; do not force/reset its checkpoint.");
            var links=await kg.SourceLinks.AsNoTracking().Where(l=>l.SourceId==source.Id && l.State=="active" && l.ScopeCode==WikidataClient.Scope).OrderBy(l=>l.ExternalId).Take(1001).ToArrayAsync();
            if(links.Length>1000)throw new Exception("Pilot scope exceeded.");
            var catalogIds=links.Select(l=>l.CatalogId).ToArray();var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>catalogIds.Contains(c.Id) && c.Status=="approved" && c.IsActive && c.CityKey=="dalat").ToArrayAsync();
            var eligible=links.Where(l=>catalog.Any(c=>c.Id==l.CatalogId) && WikidataClient.IsQid(l.ExternalId)).OrderBy(l=>l.ExternalId,StringComparer.Ordinal).ToArray();
            var batch=eligible.Where(l=>state?.Cursor==null || string.CompareOrdinal(l.ExternalId,state.Cursor)>0).Take(2).ToArray();if(batch.Length==0)batch=eligible.Take(2).ToArray();
            if(batch.Length!=2 || batch.Select(l=>l.ExternalId).Distinct().Count()!=2)throw new Exception("Need exactly two unique linked source IDs.");
            var targets=batch.Select(l=>new Target(l.ExternalId,l.CatalogId,catalog.Single(c=>c.Id==l.CatalogId).Location.Name,catalog.Single(c=>c.Id==l.CatalogId).Revision)).ToArray();
            var before=await Protected();var token=KgOntology.Hash(JsonSerializer.Serialize(new{Targets=targets,State=state?.Revision,Policy=policy[0].Id,Protected=before}));
            return new(token,before,state?.Revision,targets);
        }
        if(mode=="preview")
        {
            if(File.Exists(Dir+"/receipt.json"))throw new InvalidOperationException("Pilot already recorded; use status/verify, not another enqueue.");
            var preview=await Prepare();await File.WriteAllTextAsync(Dir+"/preview.json",JsonSerializer.Serialize(preview,Json));Console.WriteLine(JsonSerializer.Serialize(preview));return;
        }
        if(mode=="enqueue" && !File.Exists(Dir+"/receipt.json"))
        {
            var reviewed=JsonSerializer.Deserialize<Preview>(await File.ReadAllTextAsync(Dir+"/preview.json"),Json)!;var fresh=await Prepare();if(reviewed.Token!=fresh.Token)throw new Exception("Preview changed; review again.");
            // Process-local override for one Tick; no settings/environment of the running API are changed.
            var oneOff=new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:Recurring:Enabled","true"},{"KnowledgeGraph:Recurring:EditorUserId","1"},{"KnowledgeGraph:Recurring:BatchSize","2"},{"KnowledgeGraph:Recurring:IntervalMinutes","1440"},{"KnowledgeGraph:Recurring:Scope",WikidataClient.Scope}}).Build();
            var outcome=await new KgRecurringSchedule(kg,db,oneOff).Tick();
            if(outcome.Outcome!="enqueued" || outcome.JobId==null || outcome.Items!=2)throw new InvalidOperationException("One-off tick did not enqueue: "+outcome.Outcome);
            var ids=await kg.IngestionItems.AsNoTracking().Where(i=>i.JobId==outcome.JobId).OrderBy(i=>i.Sequence).Select(i=>i.ExternalId).ToArrayAsync();
            if(!ids.SequenceEqual(fresh.Targets.Select(t=>t.ExternalId)))throw new Exception("Enqueued manifest differs from reviewed preview.");
            await File.WriteAllTextAsync(Dir+"/receipt.json",JsonSerializer.Serialize(new Receipt(outcome.JobId.Value,fresh.Token,fresh.ProtectedBefore,fresh.Targets,DateTimeOffset.UtcNow),Json));
        }
        var receipt=JsonSerializer.Deserialize<Receipt>(await File.ReadAllTextAsync(Dir+"/receipt.json"),Json)!;
        var job=await kg.IngestionJobs.AsNoTracking().SingleAsync(j=>j.Id==receipt.JobId);var items=await kg.IngestionItems.AsNoTracking().Where(i=>i.JobId==job.Id).OrderBy(i=>i.Sequence).ToArrayAsync();
        var attempts=await kg.FetchAttempts.AsNoTracking().Where(a=>a.JobId==job.Id).OrderBy(a=>a.StartedAt).Select(a=>new{a.RequestKey,a.HttpStatus,a.ErrorCode,a.StartedAt,a.CompletedAt,a.RetryAfter,a.DocumentVersionId}).ToArrayAsync();
        var run=await kg.ImportRuns.AsNoTracking().SingleAsync(r=>r.Id==job.ImportRunId);if(!run.ActorKey.StartsWith(KgRecurringSchedule.ActorPrefix) || job.RequestedBy!=1)throw new Exception("Not the authorized owned job.");
        var sourceId=job.SourceId;var sourceKeys=receipt.Targets.Select(t=>t.ExternalId).ToArray();
        var staged=await kg.StagedEntities.AsNoTracking().Where(c=>c.SourceId==sourceId && sourceKeys.Contains(c.ExternalId)).OrderBy(c=>c.ExternalId).ThenBy(c=>c.SourceRevision).Select(c=>new{c.Id,c.ExternalId,c.SourceRevision,c.ParserVersion,c.Status,c.DocumentVersionId}).ToArrayAsync();
        var duplicates=staged.GroupBy(c=>new{c.ExternalId,c.SourceRevision,c.ParserVersion}).Any(g=>g.Count()>1);var unchanged=receipt.ProtectedBefore==await Protected();
        var terminal=job.CompletedAt.HasValue;
        var report=new{CheckedAt=DateTimeOffset.UtcNow,Job=new{job.Id,job.Status,job.LastErrorCode,job.NextAttemptAt,job.CompletedAt},Targets=receipt.Targets,Items=items.Select(i=>new{i.ExternalId,i.Status,i.Attempts,i.ErrorCode,i.CandidateId}),Attempts=attempts,Staged=staged,NoDuplicateRevision= !duplicates,ProtectedDataUnchanged=unchanged,RecurringStillDisabled=!KgRecurringOptions.Read(config).Enabled,Terminal=terminal};
        await File.WriteAllTextAsync(Dir+"/status.json",JsonSerializer.Serialize(report,Json));
        Console.WriteLine(JsonSerializer.Serialize(new{job.Id,job.Status,job.LastErrorCode,job.NextAttemptAt,Items=items.Select(i=>new{i.ExternalId,i.Status,i.Attempts,i.ErrorCode}),AttemptCount=attempts.Length,NoDuplicateRevision=!duplicates,ProtectedDataUnchanged=unchanged}));
        if(mode=="verify")
        {
            if(!terminal || duplicates || !unchanged)throw new Exception("Pilot is not terminal or protected-data/idempotency check failed.");
            await File.WriteAllTextAsync(Dir+"/verification.json",JsonSerializer.Serialize(report,Json));
        }
    }
}
