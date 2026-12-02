using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeOperationsChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static (CatalogAccess Access,HttpContextAccessor Http,IConfiguration Config) Editor()
    {
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:IngestionEnabled","false"}}).Build();
        return(new(http,config),http,config);
    }
    public static async Task Run()
    {
        Check(KgOperations.QuarantineCode(["coordinate_outside_pilot_area","missing_address"])=="outside_pilot_scope" && KgOperations.QuarantineCode(["multiple_current_coordinates"])=="coordinate_conflict" && KgOperations.QuarantineCode(["RAW_PRIVATE_DIAGNOSTIC"])=="source_quarantined","triage separates out-of-scope holds from coordinate conflicts without promoting either");
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var (access,http,config)=Editor();var now=DateTimeOffset.UtcNow;var source=new KgSource{SourceKey="internal:operating-review"};
        var policy=new KgSourcePolicy{SourceId=source.Id,Version="ops-fixture",Status="approved",RecordedAt=now.AddHours(-1).UtcDateTime,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true};
        var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public",Lifecycle="active"};kg.AddRange(source,policy,root,new KgPlace{EntityId=root.Id,PlaceKind="attraction"});
        var jobs=new[]{new KgIngestionJob{Status="failed"},new KgIngestionJob{Status="retry_wait",NextAttemptAt=now.AddMinutes(10).UtcDateTime},new KgIngestionJob{Status="retry_wait",NextAttemptAt=now.AddMinutes(-10).UtcDateTime},new KgIngestionJob{Status="running",LeaseExpiresAt=now.AddMinutes(-1).UtcDateTime}};
        foreach(var j in jobs){j.SourceId=source.Id;j.PolicyId=policy.Id;j.CreatedAt=now.AddHours(-1).UtcDateTime;j.UpdatedAt=now.UtcDateTime;j.LastErrorCode="DO_NOT_EXPOSE_RAW_ERROR";kg.IngestionJobs.Add(j);}
        kg.FetchAttempts.AddRange(new KgFetchAttempt{JobId=jobs[0].Id,HttpStatus=429,CompletedAt=now.UtcDateTime,RequestUrl="https://private.invalid/SECRET"},
            new KgFetchAttempt{JobId=jobs[0].Id,HttpStatus=503,CompletedAt=now.UtcDateTime,ErrorCode="SECRET_ERROR"},new KgFetchAttempt{JobId=jobs[0].Id,HttpStatus=429,CompletedAt=now.AddDays(-2).UtcDateTime});
        var rootId=root.Id;
        void Reference(string id,int days,DateTime? retention=null)
        {
            var doc=new KgSourceDocument{SourceId=source.Id,DocumentKey=id,CanonicalUrl="urn:test:"+id};var run=new KgImportRun{Kind="operating_proposal"};
            var draft=new KgOperatingDraft(rootId,"https://example.org/"+id,"Synthetic fixture",now.AddDays(-days),"PRIVATE_REVIEW_NOTE",Hours:new("unknown","Asia/Ho_Chi_Minh",[]),ReferenceFacts:[new("scope","REFERENCE_"+id)]);
            var text=JsonSerializer.Serialize(draft,KgOperatingReview.Json);var version=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentHash=KgOntology.Hash(text),ContentJson=text,RetentionDeadline=retention,RecordedAt=now.UtcDateTime};
            var target=new KgEntity{TypeCode="OpeningSchedule",ContractVersion="1.1.0",Visibility="public",Lifecycle="active"};
            var assertion=new KgAssertion{SubjectId=rootId,ObjectId=target.Id,ContractVersion="1.1.0",PredicateCode="HAS_OPENING_SCHEDULE",ReviewState="validated",EvidenceStatus="supported",KnowledgeClass="sourced"};
            assertion.ContextJson=KgOntology.Context(("serviceScope","visiting"),("calendarTier","weekly"),("lastAdmissionPolicy","unknown"),("referenceOnly","true"));assertion.ContextHash=KgOntology.Hash(assertion.ContextJson);
            var proof=new KgEvidenceFragment{DocumentVersionId=version.Id,ContentHash=version.ContentHash};
            kg.AddRange(doc,run,version,target,new KgOpeningSchedule{EntityId=target.Id,Pattern="unknown",Timezone="Asia/Ho_Chi_Minh",ServiceScope="visiting"},assertion,proof,
                new KgAssertionEvidence{AssertionId=assertion.Id,EvidenceId=proof.Id},new KgReviewDecision{AssertionId=assertion.Id,Action="approve_operational_v1",ActorKey="user:1",PolicyVersion="kg4-eligibility-v1"});
        }
        Reference("fresh",1);Reference("due",25);Reference("stale",31);Reference("expired",1,now.AddMinutes(-1).UtcDateTime);
        var old=new KgStagedEntity{SourceId=source.Id,ExternalId="Q1",Status="quarantined",CreatedAt=now.AddDays(-2).UtcDateTime};
        kg.StagedEntities.AddRange(old,new KgStagedEntity{SourceId=source.Id,ExternalId="Q1",Status="pending",CreatedAt=now.AddDays(-1).UtcDateTime},new KgStagedEntity{SourceId=source.Id,ExternalId="Q2",Status="quarantined",CreatedAt=now.UtcDateTime});
        var referenceVersion=kg.ChangeTracker.Entries<KgDocumentVersion>().Single(e=>e.Entity.ContentJson!.Contains("example.org/fresh")).Entity.Id;
        var revision=1;foreach(var item in kg.ChangeTracker.Entries<KgStagedEntity>()){item.Entity.Label="Synthetic candidate";item.Entity.SourceRevision=(revision++).ToString();item.Entity.ParserVersion=WikidataParser.Version;item.Entity.DocumentVersionId=referenceVersion;
            if(item.Entity.ExternalId=="Q2")item.Entity.DiagnosticsJson="[\"coordinate_outside_pilot_area\",\"RAW_PRIVATE_DIAGNOSTIC\"]";}
        await kg.SaveChangesAsync();
        var clock=new FixedClock(now);var ops=new KgOperations(kg,db,access,config,clock);var before=await Fingerprint(kg,db);var result=await ops.Read();
        Check(result.Counts["jobs_failed"]==1 && result.Counts["jobs_backoff"]==1 && result.Counts["jobs_retry_due"]==1 && result.Counts["jobs_lease_expired"]==1,"failed, future retry, due retry and expired lease remain distinct");
        Check(result.Counts["fetch_429_24h"]==1 && result.Counts["fetch_5xx_24h"]==1,"fetch counters use a bounded 24-hour time window");
        Check(result.Counts["references_stale"]==1 && result.Counts["references_due_7d"]==1 && result.Counts["retention_expired"]==1,"reference freshness and storage retention are separate clocks");
        Check(result.Counts["latest_quarantined"]==1,"newer valid staging revision does not leave an old quarantine in the current count");
        Check(result.Alerts.Any(a=>a.Kind=="review" && a.DisplayName=="Synthetic candidate" && a.Code=="outside_pilot_scope") && !JsonSerializer.Serialize(result).Contains("RAW_PRIVATE_DIAGNOSTIC"),"authorized triage displays a name and allowlisted reason, never arbitrary diagnostics");
        Check(!result.CollectorConfigured && !result.RecurringCollectionEnabled && !result.AutomaticDeletionEnabled && before==await Fingerprint(kg,db),"operational inspection has no collection, publication, deletion or data writes");
        var payload=JsonSerializer.Serialize(result);Check(!payload.Contains("PRIVATE_REVIEW_NOTE") && !payload.Contains("SECRET") && !payload.Contains("REFERENCE_fresh"),"overview does not expose raw documents, URLs or upstream errors");
        var refs=await new KgPublicReferences(kg,clock).Read(rootId,default);Check(refs.Length==2 && refs.All(h=>!h.Text.Contains("expired") && !h.Text.Contains("stale")),"expired retention and stale references cannot reappear through public notes");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        try{await ops.Read();throw new Exception("Unauthorized overview succeeded");}catch(UnauthorizedAccessException){Console.WriteLine("PASS ordinary account denied before metadata read");}
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"));
        kg.Policies.Add(new(){SourceId=source.Id,Version="revoked",Status="revoked",RecordedAt=now.AddMinutes(-1).UtcDateTime});await kg.SaveChangesAsync();
        Check((await new KgPublicReferences(kg,clock).Read(rootId,default)).Length==0,"a newer revoked source policy blocks older approved references");
        var revoked=await ops.Read();Check(revoked.Counts["documents_policy_blocked"]==4 && revoked.Counts["references_scanned"]==0,"operations reports blocked metadata without reading denied document payloads");
        Check(revoked.Alerts.Where(a=>a.Kind=="review").All(a=>a.DisplayName==null && a.Code=="source_quarantined" && a.Reasons!.Length==0),"source names and detailed triage reasons disappear when metadata display rights are revoked");
        await CautionClockCheck();
    }
    static async Task CautionClockCheck()
    {
        // The existing full reference suite checks aging identity cautions and frozen draft compatibility.
        await KnowledgeReferenceChecks.Run();
    }
    static async Task<string> Fingerprint(KnowledgeGraphDbContext kg,TravelPlannerDbContext db)=>KgOntology.Hash(JsonSerializer.Serialize(new{
        Jobs=await kg.IngestionJobs.AsNoTracking().OrderBy(j=>j.Id).ToArrayAsync(),Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(d=>d.Id).ToArrayAsync(),
        Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync(),
        Catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync()}));
    public static async Task Live()
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var (_,http,_)=Editor();var access=new CatalogAccess(http,config);access.RequireEditor();var before=await Fingerprint(kg,db);
        var result=await new KgOperations(kg,db,access,config).Read();var after=await Fingerprint(kg,db);Check(before==after,"SQL operational overview preserves stored records and trip history");
        var dir="docs/evidence/kg64-operations-20261111";Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(dir+"/sql-overview.json",JsonSerializer.Serialize(new{Overview=result,ExistingDataUnchanged=before==after,FingerprintBefore=before,FingerprintAfter=after},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{result.Counts,result.ReferenceScanTruncated,ExistingDataUnchanged=true}));
    }
    sealed class FixedClock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
}
