using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRetentionErasureChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> f,string text)where T:Exception{try{await f();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    public static async Task Run()
    {
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var settings=new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}};var disabled=new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var access=new CatalogAccess(http,disabled);settings["KnowledgeGraph:Retention:ManualErasureEnabled"]="true";var enabled=new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var source=new KgSource{SourceKey="erase-fixture"};var policy=new KgSourcePolicy{SourceId=source.Id,Status="approved",Version="p1",AllowStoreMetadata=true,RecordedAt=DateTime.UtcNow.AddDays(-5)};var run=new KgImportRun();kg.AddRange(source,policy,run);
        KgDocumentVersion Add(string key,bool due=true){var d=new KgSourceDocument{SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:fixture:"+key};var text=JsonSerializer.Serialize(new{Private=key});var v=new KgDocumentVersion{DocumentId=d.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=text,ContentHash=KgOntology.Hash(text),RetentionDeadline=DateTime.UtcNow.AddDays(due?-1:3)};kg.AddRange(d,v);return v;}
        var orphan=Add("orphan");var referenced=Add("referenced");var future=Add("future",false);var privateTrip=Add("private-trip");var deniedPolicy=Add("denied-policy");
        kg.Evidence.Add(new(){DocumentVersionId=referenced.Id,ContentHash=referenced.ContentHash,Locator="fixture"});await kg.SaveChangesAsync();
        db.PlanSnapshots.Add(new(){PayloadJson=JsonSerializer.Serialize(new{VersionId=privateTrip.Id}),PayloadHash="private"});await db.SaveChangesAsync();
        var previewService=new KgRetention(kg,db,access);var preview=await previewService.Preview(limit:20);var active=new KgRetentionExecution(kg,db,access,enabled);
        KgRetentionEraseRequest Req(Guid id)=>new(id,preview.Token,Limit:20);
        await Reject<InvalidOperationException>(()=>new KgRetentionExecution(kg,db,access,disabled).Erase(Req(orphan.Id)),"manual payload erasure defaults off");
        await Reject<InvalidOperationException>(()=>active.Erase(Req(referenced.Id)),"evidence lineage prevents orphan erasure");
        await Reject<InvalidOperationException>(()=>active.Erase(Req(privateTrip.Id)),"private plan history prevents orphan erasure");
        await Reject<InvalidOperationException>(()=>active.Erase(Req(future.Id)),"not-yet-expired documents cannot be erased");
        var sourceHash=orphan.ContentHash;var snapshotBefore=JsonSerializer.Serialize(await db.PlanSnapshots.AsNoTracking().ToArrayAsync());
        var receipt=await active.Erase(Req(orphan.Id));var repeat=await active.Erase(Req(orphan.Id));
        var stored=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==orphan.Id);
        Check(receipt.Id==repeat.Id && await kg.RetentionErasures.CountAsync()==1 && stored.ContentJson==null && stored.ContentHash==sourceHash,"only expired orphan payload is erased once; identity/hash survive");
        var audit=await kg.RetentionErasures.AsNoTracking().SingleAsync();Check(!audit.PayloadJson.Contains("\"Private\"") && KgOntology.Hash(audit.PayloadJson)==audit.PayloadHash,"erasure receipt stores metadata and verified hash without source body");
        Check(snapshotBefore==JsonSerializer.Serialize(await db.PlanSnapshots.AsNoTracking().ToArrayAsync()) && await kg.Evidence.CountAsync()==1 && await kg.DocumentVersions.CountAsync()==5,"snapshots, evidence and all document identities remain unchanged");
        Check((await previewService.Preview(limit:20)).Items.Single(v=>v.VersionId==orphan.Id).Action=="payload_absent","subsequent preview distinguishes missing payload from an erasure candidate");
        await Reject<DbUpdateConcurrencyException>(()=>active.Erase(Req(deniedPolicy.Id)),"erasure changes invalidate previous page tokens");
        kg.ChangeTracker.Clear();var tamper=await kg.RetentionErasures.SingleAsync();tamper.PayloadHash="tampered";await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"erasure audit is immutable");kg.ChangeTracker.Clear();
        var restore=await kg.DocumentVersions.SingleAsync(v=>v.Id==orphan.Id);restore.ContentJson="{}";await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"ordinary writes cannot restore an erased snapshot");kg.ChangeTracker.Clear();
        kg.Policies.Add(new(){SourceId=source.Id,Version="p2",Status="revoked",RecordedAt=DateTime.UtcNow});await kg.SaveChangesAsync();preview=await previewService.Preview(limit:20);
        await Reject<InvalidOperationException>(()=>active.Erase(Req(deniedPolicy.Id)),"missing current metadata rights holds the document for separate review");
        Check(await kg.RetentionErasures.CountAsync()==1 && (await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==deniedPolicy.Id)).ContentJson!=null,"rejected processing leaves payload and receipts unchanged");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>active.Erase(Req(orphan.Id)),"ordinary accounts cannot erase or read repeated receipts");
    }
}
