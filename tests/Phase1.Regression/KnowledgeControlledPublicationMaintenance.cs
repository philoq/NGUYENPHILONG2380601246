using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeControlledPublicationMaintenance
{
    private const string Dir="docs/evidence/kg63-publication-20261111";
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
        var identity=new KgIdentityProjection(kg,db,access);
        var sync=new KgCatalogSynchronizer(new KnowledgeGraphService(kg,db,access,KgOntology.Default),access,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<KgCatalogSynchronizer>.Instance,identity);
        var updates=new KgSourceUpdates(kg,db,access);var publisher=new KgPublicationService(kg,db,access,sync);
        var policy=new KgDecisionPolicy(kg,updates,publisher);
        var service=new KgControlledPublication(policy,publisher,updates,db,access,sync);
        if(mode=="preview")
        {
            var preview=await service.Preview(limit:30);
            await File.WriteAllTextAsync(Dir+"/preview.json",JsonSerializer.Serialize(preview,Json));
            Console.WriteLine(JsonSerializer.Serialize(new{preview.Token,Items=preview.Items.Select(i=>new{i.ExternalId,i.Label,i.TargetId}),preview.Excluded}));return;
        }
        if(mode is not ("apply" or "repair"))throw new ArgumentException("Unknown publication maintenance mode.");
        var reviewed=JsonSerializer.Deserialize<KgControlledPreview>(await File.ReadAllTextAsync(Dir+"/preview.json"),Json)!;
        if(mode=="apply" && reviewed.Token!=(await service.Preview(limit:30)).Token)throw new InvalidOperationException("Publication preview changed; inspect fresh preview first.");
        if(reviewed.Items.Length!=7)throw new InvalidOperationException("Expected the seven reviewed pilot proposals; re-review changed scope.");
        var guardRollbackVerified=false;
        try
        {
            await publisher.Publish(new([new(reviewed.Items[0].CandidateId,"unused","attraction")],"SQL guard rollback probe"),default,
                async ct=>{await kg.Entities.CountAsync(ct);throw new InvalidOperationException("kg63_guard_probe");},synchronize:false);
        }
        catch(InvalidOperationException ex)when(ex.Message=="kg63_guard_probe"){guardRollbackVerified=true;}
        if(!guardRollbackVerified)throw new Exception("Guard rollback was not exercised.");
        await kg.Entities.CountAsync(); // The independent KG connection must remain usable after unbinding the shared SQL transaction.
        var before=JsonSerializer.SerializeToElement(await Fingerprint());
        await File.WriteAllTextAsync(Dir+"/fingerprint-before-"+mode+".json",JsonSerializer.Serialize(before,Json));
        var result=await service.Apply(new(reviewed.Token,"Công bố 7 đề xuất KG-6.3 theo yêu cầu; giữ nguyên hồ sơ thiếu dữ liệu và mâu thuẫn.",Limit:30));
        await File.WriteAllTextAsync(Dir+"/result-"+mode+".json",JsonSerializer.Serialize(result,Json));
        var retry=await service.Apply(new(reviewed.Token,"Đối chiếu gửi lại cùng lô",Limit:30));
        if(!retry.AlreadyApplied || retry.AuditId!=result.AuditId)throw new Exception("Publication idempotency failed.");
        var after=JsonSerializer.SerializeToElement(await Fingerprint());
        var protectedUnchanged=new[]{"Policies","Facts","Snapshots","Trips"}.All(k=>before.GetProperty(k).GetString()==after.GetProperty(k).GetString());
        if(!protectedUnchanged || !result.Sync.Succeeded)throw new Exception("Publication requires inspection: protected-data or projection verification failed.");
        var decisions=await policy.Preview(limit:30);var index=await updates.IndexPreview();
        var catalogIds=result.Items.EnumerateArray().Select(i=>i.GetProperty("CatalogId").GetInt32()).ToArray();
        var eligibility=await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2});
        var verification=new{result.AuditId,result.Sync,ResultCount=result.Items.GetArrayLength(),IdempotencyVerified=true,GuardRollbackAndConnectionVerified=guardRollbackVerified,ProtectedDataUnchanged=protectedUnchanged,
            Decisions=decisions.Counts,index.AlreadyIndexed,index.Ready,index.Held,CatalogIds=catalogIds,
            PublishedCandidateReadiness=eligibility.Candidates.Where(i=>catalogIds.Contains(i.CatalogId)).Select(i=>new{i.CatalogId,i.Name,i.ModelEligible,i.IdentityRisk,i.OperationRisk,i.Reasons})};
        await File.WriteAllTextAsync(Dir+"/verification.json",JsonSerializer.Serialize(verification,Json));
        await File.WriteAllTextAsync(Dir+"/decisions-after.json",JsonSerializer.Serialize(decisions,Json));
        Console.WriteLine(JsonSerializer.Serialize(verification));
    }
}
