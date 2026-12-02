using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRetentionChecks
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    public static async Task Run()
    {
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var clock=new MutableClock(DateTimeOffset.UtcNow);var source=new KgSource{SourceKey="retention-fixture"};var policy=new KgSourcePolicy{SourceId=source.Id,Version="p1",Status="approved",AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.AddDays(-10).UtcDateTime};
        var run=new KgImportRun{Kind="legacy_record"};kg.AddRange(source,policy,run);
        KgDocumentVersion Version(string key,DateTime? deadline)
        {
            var doc=new KgSourceDocument{SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:fixture:"+key};var text=JsonSerializer.Serialize(new{Secret="PRIVATE_SOURCE_BODY_"+key});
            var version=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=text,ContentHash=KgOntology.Hash(text),RetentionDeadline=deadline};kg.AddRange(doc,version);return version;
        }
        var expired=Version("expired",clock.Now.AddDays(-1).UtcDateTime);var linked=Version("linked",clock.Now.AddDays(-2).UtcDateTime);
        var snapshotVersion=Version("snapshot",clock.Now.AddDays(-1).UtcDateTime);var upcoming=Version("upcoming",clock.Now.AddDays(5).UtcDateTime);var noDeadline=Version("no-deadline",null);
        var legacyVersion=Version("legacy-trip",clock.Now.AddDays(-1).UtcDateTime);
        var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public"};var name=new KgEntity{TypeCode="NameVariant",ContractVersion="1.0.0",Visibility="public"};
        var evidence=new KgEvidenceFragment{DocumentVersionId=linked.Id,ContentHash=linked.ContentHash,Locator="fixture"};var context=KgOntology.Context(("language","und"),("nameKind","primary"));
        var assertion=new KgAssertion{SubjectId=root.Id,ObjectId=name.Id,ContractVersion="1.0.0",PredicateCode="NAMED_AS",ContextJson=context,ContextHash=KgOntology.Hash(context),ReviewState="validated",EvidenceStatus="supported",RecordedAt=clock.Now.AddDays(-5).UtcDateTime,RecordedTo=clock.Now.AddDays(-1).UtcDateTime};
        kg.AddRange(root,name,new KgPlace{EntityId=root.Id,PlaceKind="attraction"},new KgName{EntityId=name.Id,Text="Synthetic",NormalizedText="synthetic",Language="und",NameKind="primary"},evidence,assertion,new KgAssertionEvidence{AssertionId=assertion.Id,EvidenceId=evidence.Id});await kg.SaveChangesAsync();
        db.PlanSnapshots.Add(new(){Id=Guid.NewGuid(),PayloadJson=JsonSerializer.Serialize(new{ProofHash=snapshotVersion.ContentHash.ToLowerInvariant(),Private="PRIVATE_TRIP_NAME"}),PayloadHash="fixture"});await db.SaveChangesAsync();
        db.Itineraries.Add(new(){ItineraryId=42,Title="PRIVATE_LEGACY_TRIP",AiPlanningInputJson=JsonSerializer.Serialize(new{VersionId=legacyVersion.Id})});await db.SaveChangesAsync();
        var service=new KgRetention(kg,db,access,clock);var before=await Fingerprint(kg,db);var all=await service.Preview(limit:20);
        Check(all.ExpiredTotal==4 && all.DueWithin7DaysTotal==1 && all.Items.Length==5 && all.Items.All(i=>i.VersionId!=noDeadline.Id),"only explicit retention deadlines enter the preview; rights limitations do not invent a deletion deadline");
        Check(all.Items.Single(i=>i.VersionId==legacyVersion.Id).References.SavedTrips==1,"saved planning context preserves legacy trip references");
        Check(all.Items.Single(i=>i.VersionId==expired.Id).Action=="review_unreferenced" && !all.DeletionEnabled,"unreferenced expiry still requires review and never enables deletion");
        var linkedRow=all.Items.Single(i=>i.VersionId==linked.Id);Check(linkedRow.References.Evidence==1 && linkedRow.References.AssertionLinks==1 && linkedRow.Action=="review_preserve_lineage","closed historical assertions still protect evidence lineage");
        Check(all.Items.Single(i=>i.VersionId==snapshotVersion.Id).References.PlanSnapshots==1,"hash-only references in private plan history are counted case-insensitively");
        Check(all.Items.Single(i=>i.VersionId==upcoming.Id).Action=="not_due","upcoming retention is not treated as expired");
        var json=JsonSerializer.Serialize(all);Check(!json.Contains("PRIVATE_SOURCE_BODY") && !json.Contains("PRIVATE_TRIP_NAME") && !json.Contains("PRIVATE_LEGACY_TRIP"),"preview returns only IDs, digests and counts, never source or private trip text");
        var ids=new List<Guid>();Guid? cursor=null;do{var page=await service.Preview(cursor,1);ids.AddRange(page.Items.Select(i=>i.VersionId));cursor=page.NextCursor;}while(cursor.HasValue);
        Check(ids.Count==5 && ids.Distinct().Count()==5,"keyset pagination visits every due document once");
        var receipt=await service.Record(new(all.Token,Limit:20));var repeat=await service.Record(new(all.Token,Limit:20));
        Check(receipt.Id==repeat.Id && await kg.RetentionAssessments.CountAsync()==1 && (await service.Read(receipt.Id)).PayloadHash==receipt.PayloadHash,"recording the same review is idempotent and readable by immutable hash");
        Check(before==await Fingerprint(kg,db),"assessment only appends audit metadata; source, evidence, assertions and plan snapshots stay unchanged");
        var audit=await kg.RetentionAssessments.SingleAsync();audit.PayloadHash="tampered";
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"EF rejects rewriting a retention assessment");kg.ChangeTracker.Clear();
        var original=await service.Preview(limit:20);db.PlanSnapshots.Add(new(){Id=Guid.NewGuid(),PayloadJson=JsonSerializer.Serialize(new{VersionId=expired.Id}),PayloadHash="another"});await db.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>service.Record(new(original.Token,Limit:20)),"new references invalidate a stale preview token");
        var timed=await service.Preview(limit:20);clock.Now=clock.Now.AddDays(6);
        await Reject<DbUpdateConcurrencyException>(()=>service.Record(new(timed.Token,Limit:20)),"crossing a retention deadline invalidates the old review token");
        var policyPreview=await service.Preview(limit:20);kg.Policies.Add(new(){SourceId=source.Id,Version="p2",Status="revoked",RecordedAt=clock.Now.UtcDateTime});await kg.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>service.Record(new(policyPreview.Token,Limit:20)),"policy changes invalidate the review even though preview never reads source content");
        for(var i=0;i<2000;i++)db.PlanSnapshots.Add(new(){Id=Guid.NewGuid(),PayloadJson="{}",PayloadHash="synthetic"});await db.SaveChangesAsync();
        var bounded=await service.Preview(limit:20);Check(bounded.Items.All(i=>!i.HistoryScanComplete && i.References.PlanSnapshots==null && i.Action=="review_incomplete_history"),"oversized history remains unknown and never becomes unreferenced");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>service.Preview(),"ordinary accounts cannot inspect private lineage metadata");
        await Reject<UnauthorizedAccessException>(()=>service.Read(receipt.Id),"ordinary accounts cannot read retention history");
    }
    static async Task<string> Fingerprint(KnowledgeGraphDbContext kg,TravelPlannerDbContext db)=>KgOntology.Hash(JsonSerializer.Serialize(new{
        Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),Evidence=await kg.Evidence.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync()}));
    static async Task Reject<T>(Func<Task> action,string message)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+message);return;}throw new Exception(message);}
    sealed class MutableClock(DateTimeOffset now):TimeProvider{public DateTimeOffset Now=now;public override DateTimeOffset GetUtcNow()=>Now;}
}
