using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeSourceUpdateMaintenance
{
    private const string Dir="docs/evidence/kg61-62-updates-20261111";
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
        if(mode is "schema-preview" or "schema-apply")
        {
            var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();
            if(pending.Any(m=>m!="20261111090000_KgSourceUpdateIndex"))throw new InvalidOperationException("Unrelated KG migrations are pending: "+string.Join(",",pending));
            if(mode=="schema-apply")await kg.Database.MigrateAsync();
            var schema=new{PendingBefore=pending,Applied=mode=="schema-apply",Context="KnowledgeGraphDbContext",PublicationEnabled=false};
            await File.WriteAllTextAsync(Dir+"/"+mode+".json",JsonSerializer.Serialize(schema,Json));Console.WriteLine(JsonSerializer.Serialize(schema));return;
        }
        var service=new KgSourceUpdates(kg,db,access);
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
        if(mode=="preview")
        {
            var index=await service.IndexPreview();await File.WriteAllTextAsync(Dir+"/index-before.json",JsonSerializer.Serialize(index,Json));
            var updates=await service.Preview(limit:30);await File.WriteAllTextAsync(Dir+"/updates-before.json",JsonSerializer.Serialize(updates,Json));
            Console.WriteLine(JsonSerializer.Serialize(new{index.Ready,index.AlreadyIndexed,index.Held,PublicationEnabled=false}));return;
        }
        if(mode!="backfill")throw new ArgumentException("Unknown source-update maintenance mode.");
        var reviewed=JsonSerializer.Deserialize<KgIndexPreview>(await File.ReadAllTextAsync(Dir+"/index-before.json"),Json)!;
        var fresh=await service.IndexPreview();if(reviewed.Token!=fresh.Token)throw new InvalidOperationException("Source-index preview changed; review fresh preview first.");
        var before=await Fingerprint();await File.WriteAllTextAsync(Dir+"/fingerprint-before.json",JsonSerializer.Serialize(before,Json));
        var applied=await service.BuildIndex(new(fresh.Token));
        var after=await Fingerprint();if(JsonSerializer.Serialize(before)!=JsonSerializer.Serialize(after))throw new Exception("Existing data fingerprint changed; inspect before continuing.");
        var afterIndex=await service.IndexPreview();var updatesAfter=await service.Preview(limit:30);
        await File.WriteAllTextAsync(Dir+"/index-after.json",JsonSerializer.Serialize(afterIndex,Json));
        await File.WriteAllTextAsync(Dir+"/updates-after.json",JsonSerializer.Serialize(updatesAfter,Json));
        // Verify SQL uniqueness in a transaction; preserve the successfully indexed technical rows.
        var first=await kg.SourceLinks.AsNoTracking().FirstOrDefaultAsync();var duplicateRejected=first==null;
        if(first!=null)
        {
            await using var tx=await kg.Database.BeginTransactionAsync();
            var duplicate=JsonSerializer.Deserialize<KgSourceLink>(JsonSerializer.Serialize(first))!;duplicate.Id=Guid.NewGuid();kg.Add(duplicate);
            try{await kg.SaveChangesAsync();}
            catch(DbUpdateException ex)when(ex.InnerException is SqlException sql && sql.Number is 2601 or 2627){duplicateRejected=true;}
            await tx.RollbackAsync();kg.ChangeTracker.Clear();
            if(!duplicateRejected)throw new Exception("Source-link uniqueness constraint was not enforced.");
        }
        var verification=new{Applied=applied,ExistingDataUnchanged=true,UniqueConstraintVerified=duplicateRejected,PublicationEnabled=false,NetworkRequests=0,
            afterIndex.Ready,afterIndex.AlreadyIndexed,afterIndex.Held};
        await File.WriteAllTextAsync(Dir+"/verification.json",JsonSerializer.Serialize(verification,Json));Console.WriteLine(JsonSerializer.Serialize(verification));
    }
}
