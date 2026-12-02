using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeRetentionMaintenance
{
    public static async Task Run(string mode,bool execution=false)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "verify" or "record" or "sql-checks"))throw new ArgumentException("Unknown retention maintenance mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"RetentionMaintenance"))}},config);access.RequireEditor();
        var dir=execution?"docs/evidence/kg644-retention-20261112":"docs/evidence/kg643-retention-20261111";Directory.CreateDirectory(dir);var json=new JsonSerializerOptions{WriteIndented=true};
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),Evidence=await kg.Evidence.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),
            Catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(d=>d.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();if(pending.Any(m=>m!=(execution?"20261112010000_KgRetentionExecution":"20261111120000_KgRetentionAssessments")))throw new Exception("Unrelated KG migrations pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        var service=new KgRetention(kg,db,access);KgRetentionPreview? preview=null;KgRetentionReceipt? receipt=null;
        if(mode=="sql-checks")
        {
            if(!execution || pending.Length>0)throw new Exception("Reviewed execution schema is required");
            var auditCount=await kg.RetentionErasures.CountAsync();
            await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var candidates=await kg.Policies.AsNoTracking().Where(p=>p.Status=="approved" && p.AllowStoreMetadata && p.RecordedAt<=DateTime.UtcNow && (p.ExpiresAt==null || p.ExpiresAt>DateTime.UtcNow)).ToArrayAsync();
                var policy=candidates.OrderByDescending(p=>p.RecordedAt).FirstOrDefault(p=>!kg.Policies.Any(n=>n.SourceId==p.SourceId && n.Id!=p.Id && n.RecordedAt>=p.RecordedAt))??throw new Exception("No current metadata policy for rollback fixture");
                var run=await kg.ImportRuns.AsNoTracking().FirstAsync();
                var doc=new KgSourceDocument{SourceId=policy.SourceId,DocumentKey="kg644-fixture-"+Guid.NewGuid().ToString("N"),CanonicalUrl="urn:kg644:rollback-fixture"};
                const string content="{\"privateFixture\":\"not-a-travel-source\"}";
                var v=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=content,ContentHash=KgOntology.Hash(content),RetentionDeadline=DateTime.UtcNow.AddDays(-1),RecordedAt=DateTime.UtcNow};
                kg.AddRange(doc,v);await kg.SaveChangesAsync();var beforeErase=await service.Preview(limit:20);
                if(!beforeErase.Items.Any(i=>i.VersionId==v.Id))throw new Exception("Fixture outside bounded preview");
                var enabled=new ConfigurationBuilder().AddConfiguration(config).AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:Retention:ManualErasureEnabled","true"}}).Build();
                var executor=new KgRetentionExecution(kg,db,access,enabled);var request=new KgRetentionEraseRequest(v.Id,beforeErase.Token,Limit:20);
                var result=await executor.Erase(request);var repeated=await executor.Erase(request);
                if(result.Id!=repeated.Id || await kg.DocumentVersions.AsNoTracking().AnyAsync(d=>d.Id==v.Id && d.ContentJson!=null) || !await kg.RetentionErasures.AnyAsync(a=>a.VersionId==v.Id))throw new Exception("SQL erasure or idempotency failed");
                Console.WriteLine("PASS SQL shared serializable transaction, trigger-approved orphan erasure, immutable metadata and idempotency");
                await tx.RollbackAsync();kg.ChangeTracker.Clear();
                if(await kg.DocumentVersions.AnyAsync(d=>d.Id==v.Id) || await kg.RetentionErasures.AnyAsync(a=>a.Id==result.Id))throw new Exception("Rollback left fixture or receipt behind");
                Console.WriteLine("PASS rollback removes both synthetic payload changes and receipt; production sources were not erased");
            });
            if(await kg.RetentionErasures.CountAsync()!=auditCount)throw new Exception("Rollback changed erasure history");
        }
        if(mode is "verify" or "record")
        {
            if(pending.Length>0)throw new Exception("Apply reviewed schema before verification");
            preview=await service.Preview();
            // Exercise SQL cursor translation even when production currently has no expired documents.
            await service.Preview(Guid.Parse("00000000-0000-0000-0000-000000000001"),1);
            if(mode=="record")
            {
                receipt=await service.Record(new(preview.Token));var again=await service.Record(new(preview.Token));if(receipt.Id!=again.Id)throw new Exception("Repeated recording duplicated the audit");
            }
        }
        var after=await Protected();if(before!=after)throw new Exception("Protected source or trip data changed");
        var report=new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,Before=before,After=after,Preview=preview,Receipt=receipt,DeletionEnabled=false};
        await File.WriteAllTextAsync(dir+"/"+mode+".json",JsonSerializer.Serialize(report,json));Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,Pending=pending,Expired=preview?.ExpiredTotal,Due=preview?.DueWithin7DaysTotal,ReceiptId=receipt?.Id,ProtectedDataUnchanged=true,DeletionEnabled=false}));
    }
}
