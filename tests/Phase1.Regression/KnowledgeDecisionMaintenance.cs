using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeDecisionMaintenance
{
    private const string Dir="docs/evidence/kg63-decisions-20261111";
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    public static async Task Run(string mode)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database for update-index maintenance.");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalMaintenance"))}};
        var access=new CatalogAccess(http,config);access.RequireEditor();
        if(!await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new InvalidOperationException("Local editor identity does not match the authorized account.");
        Directory.CreateDirectory(Dir);
        async Task<object> Fingerprint()
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.Revision,c.Status,c.IsActive,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).Take(10001).ToArrayAsync();
            var assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).Select(a=>new{a.Id,a.SubjectId,a.ObjectId,a.ContextHash,a.EvidenceStatus,a.ReviewState,a.RecordedTo}).Take(10001).ToArrayAsync();
            var policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).Select(p=>new{p.Id,p.Version,p.Status,p.AllowFetch,p.AllowStoreMetadata,p.AllowStoreContent,p.AllowDisplay,p.AllowModelInference,p.ExpiresAt}).Take(10001).ToArrayAsync();
            var facts=await kg.StagedFacts.AsNoTracking().OrderBy(f=>f.Id).Select(f=>new{f.Id,f.ValueHash,f.Status,f.EvidenceId}).Take(10001).ToArrayAsync();
            var snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).Take(10001).ToArrayAsync();
            var trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).Select(t=>new{t.ItineraryId,t.Title,t.StartDate,t.EndDate}).Take(10001).ToArrayAsync();
            if(new[]{catalog.Length,assertions.Length,policies.Length,facts.Length,snapshots.Length,trips.Length}.Any(n=>n>10000))throw new InvalidOperationException("Fingerprint scope requires partitioning.");
            return new{Catalog=KgOntology.Hash(JsonSerializer.Serialize(catalog)),Assertions=KgOntology.Hash(JsonSerializer.Serialize(assertions)),Policies=KgOntology.Hash(JsonSerializer.Serialize(policies)),
                Facts=KgOntology.Hash(JsonSerializer.Serialize(facts)),Snapshots=KgOntology.Hash(JsonSerializer.Serialize(snapshots)),Trips=KgOntology.Hash(JsonSerializer.Serialize(trips))};
        }
        if(mode is "schema-preview" or "schema-apply")
        {
            var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();
            if(pending.Any(m=>m!="20261111100000_KgDecisionDryRuns"))throw new InvalidOperationException("Unrelated KG migrations pending.");
            if(mode=="schema-apply")await kg.Database.MigrateAsync();
            var schema=new{PendingBefore=pending,Applied=mode=="schema-apply",PublicationEnabled=false};
            await File.WriteAllTextAsync(Dir+"/"+mode+".json",JsonSerializer.Serialize(schema,Json));Console.WriteLine(JsonSerializer.Serialize(schema));return;
        }
        var updates=new KgSourceUpdates(kg,db,access);
        var policy=new KgDecisionPolicy(kg,updates,new KgPublicationService(kg,db,access));
        var service=new KgDecisionRuns(kg,policy,access);
        var before=JsonSerializer.Serialize(await Fingerprint());
        var preview=await service.Preview(limit:30);
        if(mode=="preview")
        {
            await File.WriteAllTextAsync(Dir+"/preview.json",JsonSerializer.Serialize(preview,Json));
            Console.WriteLine(JsonSerializer.Serialize(new{preview.Counts,preview.Token,preview.PublicationEnabled}));return;
        }
        if(mode!="record")throw new ArgumentException("Unknown KG-6.3 maintenance mode.");
        var reviewed=JsonSerializer.Deserialize<KgDecisionPreview>(await File.ReadAllTextAsync(Dir+"/preview.json"),Json)!;
        if(reviewed.Token!=preview.Token)throw new InvalidOperationException("Decision preview changed; inspect fresh preview first.");
        var run=await service.Create(new(preview.Token,Limit:30));
        if((await service.Create(new(preview.Token,Limit:30))).Id!=run.Id)throw new Exception("Run idempotency failed.");
        var unchanged=before==JsonSerializer.Serialize(await Fingerprint());
        if(!unchanged)throw new Exception("Existing data changed during dry run.");
        var triggerRejected=false;
        await using(var tx=await kg.Database.BeginTransactionAsync())
        {
            try{await kg.Database.ExecuteSqlInterpolatedAsync($"UPDATE KgDecisionRuns SET ServiceIdentity=ServiceIdentity WHERE Id={run.Id}");}
            catch(SqlException ex)when(ex.Number==51000){triggerRejected=true;}
            await tx.RollbackAsync();
        }
        if(!triggerRejected)throw new Exception("Immutable audit SQL trigger not enforced.");
        await File.WriteAllTextAsync(Dir+"/record.json",JsonSerializer.Serialize(run,Json));
        var verification=new{run.Id,run.PayloadHash,run.IsCurrentPreview,Counts=preview.Counts,ExistingDataUnchanged=unchanged,ImmutableSqlTriggerVerified=triggerRejected,
            PublicationEnabled=false,NetworkRequests=0};
        await File.WriteAllTextAsync(Dir+"/verification.json",JsonSerializer.Serialize(verification,Json));Console.WriteLine(JsonSerializer.Serialize(verification));
    }
}
