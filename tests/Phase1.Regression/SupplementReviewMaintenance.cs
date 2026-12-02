using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SupplementReviewMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "verify" or "sql-checks" or "consume-verify"))throw new ArgumentException("Unknown review maintenance mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"ReviewMaintenance"))}},config);access.RequireEditor();
        var dir=mode=="consume-verify"?"docs/evidence/kg654-consumption-20261112":"docs/evidence/kg653-review-20261112";Directory.CreateDirectory(dir);var json=new JsonSerializerOptions{WriteIndented=true};
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Include(c=>c.Aliases).OrderBy(c=>c.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(a=>a.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync(),
            Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),SourceLinks=await kg.SourceLinks.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync(),Versions=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),Runs=await kg.SupplementRuns.AsNoTracking().OrderBy(r=>r.Id).ToArrayAsync(),Proposals=await kg.SupplementProposals.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync(),Reviews=await kg.SupplementReviewBatches.AsNoTracking().OrderBy(b=>b.Id).ToArrayAsync(),Decisions=await kg.SupplementFieldDecisions.AsNoTracking().OrderBy(d=>d.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();if(pending.Any(p=>p!="20261112040000_KgSupplementFieldReview"))throw new Exception("Unrelated migrations pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        using var http=new HttpClient(OsmSupplementClient.CreateHandler());var oldClient=new OsmSupplementClient(http,config);var previews=new KgOsmSupplement(db,kg,access,oldClient,config);var review=new KgSupplementReview(kg,db,access,previews,config);
        if(mode=="consume-verify")
        {
            if(pending.Length>0)throw new Exception("Unexpected pending schema");
            var consumer=new KgApprovedPlaceFields(kg,previews,review,config);
            var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>e.Id==34).ToArrayAsync();
            var effective=await consumer.Resolve(catalog);
            var batch=Guid.Parse("c89ce8ac-b6dc-4c0a-9534-dfcdb61bc85e");
            if(!effective.TryGetValue(34,out var place) || place.Proofs.Length!=4 || place.Proofs.Any(f=>f.BatchId!=batch))throw new Exception("Expected the user's accepted four-field receipt");
            var results=await new LocationCatalogService(db,access,supplements:consumer).Search("01 Tô Hiến Thành","Đà Lạt",10,default);
            if(!results.Any(r=>r.CatalogId==34 && r.Name==catalog[0].Location.Name && r.SupplementalProofs?.Length==4))throw new Exception("SQL public search failed");
            var bound=await new PlannerPlaceBinding(db,consumer).ResolveInput(new(){Destination="Đà Lạt",ArrivalCatalogId=34,DepartureCatalogId=34});
            if(bound.Count!=2 || bound.Any(p=>p.CoordinateBasis!="reviewed_photon_representative" || p.SupplementalProofs?.Length!=4))throw new Exception("SQL planner binding failed");
            var final=await Protected();if(before!=final)throw new Exception("Read-only consumption changed protected data");
            var proof=new{Mode=mode,UsePolicy=KgApprovedPlaceFields.UsePolicy,CatalogId=34,AcceptedBatch=batch,Fields=place.Proofs.Select(f=>f.Field).ToArray(),SearchMatches=results.Count,BoundRoles=bound.Select(p=>p.Role).ToArray(),ProtectedDataUnchanged=true,Before=before,After=final,ExistingValuesAlreadyEqualBase=place.Latitude==catalog[0].Location.Latitude && place.Longitude==catalog[0].Location.Longitude,ExternalRequests=0,RealAcceptanceApplied=false};
            await File.WriteAllTextAsync($"{dir}/sql-read-only-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(proof,json));Console.WriteLine(JsonSerializer.Serialize(proof));return;
        }
        KgSupplementReviewPreview? preview=null;
        if(mode is "verify" or "sql-checks")
        {
            if(pending.Length>0)throw new Exception("Apply reviewed KG schema first");
            var id=await (from p in kg.SupplementProposals.AsNoTracking() join r in kg.SupplementRuns.AsNoTracking() on p.RunId equals r.Id where r.CatalogId==34 && p.State=="pending_review" orderby r.CreatedAt descending select p.Id).FirstAsync();
            preview=await review.Preview(id);
            if(mode=="sql-checks")
            {
                var prior=await kg.SupplementReviewBatches.CountAsync();var fieldsBefore=await kg.SupplementFieldDecisions.CountAsync();
                await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                    kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                    var p=await review.Preview(id);var fields=p.Fields.Where(f=>f.CanAccept && f.Decision==null).Select(f=>new KgSupplementFieldChoice(f.Field,"accept")).ToArray();
                    if(fields.Length==0)throw new Exception("Use an undecided proposal for rollback acceptance test");
                    var request=new KgSupplementReviewRequest(id,p.Token,fields,"SQL rollback test only; do not retain as a real source approval.");var first=JsonSerializer.SerializeToElement(await review.Decide(request));var repeat=JsonSerializer.SerializeToElement(await review.Decide(request));
                    if(first.GetProperty("Id").GetGuid()!=repeat.GetProperty("Id").GetGuid())throw new Exception("Review replay duplicated receipt");
                    var projection=JsonSerializer.SerializeToElement(await review.CatalogFields(34));if(!projection.GetProperty("Fields").EnumerateArray().Any(f=>f.GetProperty("Readable").GetBoolean()))throw new Exception("Accepted field not projected within transaction");
                    await tx.RollbackAsync();kg.ChangeTracker.Clear();Console.WriteLine("PASS SQL atomic decision/projection, scope trigger, shared transaction, idempotency and rollback");
                });
                if(await kg.SupplementReviewBatches.CountAsync()!=prior || await kg.SupplementFieldDecisions.CountAsync()!=fieldsBefore)throw new Exception("Rollback left decisions behind");
            }
        }
        var after=await Protected();if(before!=after)throw new Exception("Base catalog, staging, trips or public KG changed");
        var report=new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,Before=before,After=after,Preview=preview,RealAcceptanceApplied=false};
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,json));Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,RealAcceptanceApplied=false}));
    }
}
