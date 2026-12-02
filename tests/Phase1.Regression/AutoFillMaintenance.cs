using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AutoFillMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("preview" or "sql-checks" or "apply" or "verify"))throw new ArgumentException("Unknown auto-fill mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq") || (await kg.Database.GetPendingMigrationsAsync()).Any())throw new Exception("Unexpected database/editor/schema");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AutoFillMaintenance"))}},config);access.RequireEditor();
        using var client=new HttpClient();var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(client,config),config);var staging=new KgSupplementStaging(kg,db,access,previews,config);var review=new KgSupplementReview(kg,db,access,previews,config);
        var quality=new KgPlaceQualityService(kg,db,access,previews,staging,config,review:review);var auto=new KgQualityAutoFill(kg,access,quality,previews,staging,review,config,db);
        var batchIds=await kg.SupplementReviewBatches.Select(b=>b.Id).ToArrayAsync();var decisionIds=await kg.SupplementFieldDecisions.Select(d=>d.Id).ToArrayAsync();
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(t=>t.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(t=>t.Id).ToArrayAsync(),
            Batches=await kg.SupplementReviewBatches.AsNoTracking().Where(b=>batchIds.Contains(b.Id)).OrderBy(b=>b.Id).ToArrayAsync(),Decisions=await kg.SupplementFieldDecisions.AsNoTracking().Where(d=>decisionIds.Contains(d.Id)).OrderBy(d=>d.Id).ToArrayAsync(),
            Tasks=await kg.PlaceQualityTasks.AsNoTracking().OrderBy(t=>t.Id).ToArrayAsync(),Attempts=await kg.PlaceQualityAttempts.AsNoTracking().OrderBy(t=>t.Id).ToArrayAsync(),
            Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Links=await kg.SourceLinks.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Versions=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync()}));
        var before=await Protected();var plan=await auto.Preview();KgAutoFillResult? result=null;
        if(mode=="sql-checks" && plan.EligibleRows>0)
        {
            await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var current=await auto.Preview();result=await auto.Apply(new(current.Token));var replay=await auto.Apply(new(current.Token));
                if(result.Receipts.Length!=current.EligibleRows || !replay.Replay || !replay.Receipts.Select(r=>r.Id).SequenceEqual(result.Receipts.Select(r=>r.Id)))throw new Exception("SQL automatic decision or replay failed");
                await tx.RollbackAsync();kg.ChangeTracker.Clear();
            });
            if(await kg.SupplementReviewBatches.CountAsync()!=batchIds.Length || await kg.SupplementFieldDecisions.CountAsync()!=decisionIds.Length)throw new Exception("SQL rollback left automatic decisions behind");
        }
        if(mode=="apply")
        {
            result=await auto.Apply(new(plan.Token));var replay=await auto.Apply(new(plan.Token));
            if(result.Receipts.Length>0 && (!replay.Replay || !replay.Receipts.Select(r=>r.Id).SequenceEqual(result.Receipts.Select(r=>r.Id))))throw new Exception("Replay mismatch");
        }
        var after=await Protected();if(before!=after)throw new Exception("Protected data changed");
        var post=await auto.Preview();
        int[] consumed=[];
        if(mode=="verify")
        {
            var entries=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>e.Id==15 || e.Id==17 || e.Id==26).ToArrayAsync();
            var effective=await new KgApprovedPlaceFields(kg,previews,review,config).Resolve(entries);
            consumed=effective.Where(p=>p.Value.Proofs.Any(f=>f.Field=="photon.street")).Select(p=>p.Key).OrderBy(id=>id).ToArray();
            if(!consumed.SequenceEqual(new[]{15,17,26}) || entries.Any(e=>effective[e.Id].Latitude!=e.Location.Latitude || effective[e.Id].Longitude!=e.Location.Longitude))throw new Exception("New automatic address fields not consumed safely");
        }
        var report=new{Mode=mode,Policy=KgCanonicalAddressFill.Policy,ProtectedDataUnchanged=true,Before=before,After=after,ExternalRequests=0,
            Preview=new{plan.Enabled,plan.EligibleRows,Rows=plan.Rows.Select(r=>new{r.CatalogId,r.Name,r.Reasons,Fields=r.Fields.Select(f=>new{f.Field,f.Eligible,f.Reasons})})},
            Result=result,RemainingEligibleRows=post.EligibleRows,ConsumedCatalogIds=consumed,RolledBack=mode=="sql-checks",RealAcceptanceApplied=mode=="apply" && result?.Receipts.Length>0};
        var dir="docs/evidence/kg659-auto-fill-20261112";Directory.CreateDirectory(dir);await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,plan.EligibleRows,Result=result,RemainingEligibleRows=post.EligibleRows,ConsumedCatalogIds=consumed,ProtectedDataUnchanged=true,ExternalRequests=0,RolledBack=mode=="sql-checks"}));
    }
}
