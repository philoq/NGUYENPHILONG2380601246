using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SupplementStagingMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "policy-preview" or "policy-apply" or "verify" or "sql-checks" or "stage-samples"))throw new ArgumentException("Unknown mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"StagingMaintenance"))}},config);access.RequireEditor();
        var dir="docs/evidence/kg652-staging-20261112";Directory.CreateDirectory(dir);var json=new JsonSerializerOptions{WriteIndented=true};
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Include(c=>c.Aliases).OrderBy(c=>c.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(d=>d.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync(),
            Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),SourceLinks=await kg.SourceLinks.AsNoTracking().OrderBy(l=>l.Id).ToArrayAsync(),
            OldSources=await kg.DocumentVersions.AsNoTracking().Where(v=>v.CaptureKind!="photon_geojson").OrderBy(v=>v.Id).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();if(pending.Any(p=>p!="20261112030000_KgSupplementStaging"))throw new Exception("Unrelated KG migrations pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        if(mode=="policy-apply")
        {
            if(pending.Length>0)throw new Exception("Apply reviewed KG schema first");
            await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:PhotonPolicy',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Policy review busy.',1;");
                var source=await kg.Sources.SingleOrDefaultAsync(s=>s.SourceKey==KgPhotonPolicy.SourceKey);
                if(source==null){source=new(){SourceKey=KgPhotonPolicy.SourceKey,Publisher="Photon / komoot · OpenStreetMap contributors",SourceType="geocoder",CreatedAt=DateTime.UtcNow};kg.Sources.Add(source);}
                var policies=await kg.Policies.Where(p=>p.SourceId==source.Id).ToArrayAsync();
                if(policies.Length>0){await KgPhotonPolicy.Require(kg,DateTime.UtcNow,default);}
                else kg.Policies.Add(new(){SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=DateTime.UtcNow});
                await kg.SaveChangesAsync();await tx.CommitAsync();
            });
        }
        using var oldHttp=new HttpClient(OsmSupplementClient.CreateHandler());using var photonHttp=new HttpClient(PhotonClient.CreateHandler());var oldClient=new OsmSupplementClient(oldHttp,config);
        var provider=new PhotonProvider(new PhotonClient(photonHttp,config),config);var previews=new KgOsmSupplement(db,kg,access,oldClient,config,[provider]);var service=new KgSupplementStaging(kg,db,access,previews,config);
        var receipts=new List<JsonElement>();
        if(mode=="sql-checks")
        {
            var previous=await kg.SupplementRuns.CountAsync();var rawBefore=await kg.DocumentVersions.CountAsync();
            await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                using var fixtureHttp=new HttpClient(new SupplementStagingChecks.Handler(SupplementStagingChecks.Fixture()));
                var fake=new PhotonProvider(new PhotonClient(fixtureHttp,config),config);var fixturePreview=new KgOsmSupplement(db,kg,access,oldClient,config,[fake]);var fixtureService=new KgSupplementStaging(kg,db,access,fixturePreview,config);
                var p=await fixturePreview.Preview(34,provider:"photon");var first=JsonSerializer.SerializeToElement(await fixtureService.Stage(new(34,p.Token)));var again=JsonSerializer.SerializeToElement(await fixtureService.Stage(new(34,p.Token)));
                if(first.GetProperty("Id").GetGuid()!=again.GetProperty("Id").GetGuid() || !first.GetProperty("Readable").GetBoolean())throw new Exception("SQL staging/idempotency failed");
                await tx.RollbackAsync();kg.ChangeTracker.Clear();
                Console.WriteLine("PASS SQL shared transaction, photon capture guard, idempotent staging and rollback");
            });
            if(await kg.SupplementRuns.CountAsync()!=previous || await kg.DocumentVersions.CountAsync()!=rawBefore)throw new Exception("SQL fixture survived rollback");
        }
        if(mode=="stage-samples")foreach(var id in new[]{2,23,34})
        {
            var p=await previews.Preview(id,provider:"photon");var first=JsonSerializer.SerializeToElement(await service.Stage(new(id,p.Token)));var again=JsonSerializer.SerializeToElement(await service.Stage(new(id,p.Token)));
            if(first.GetProperty("Id").GetGuid()!=again.GetProperty("Id").GetGuid())throw new Exception("Duplicate staging receipt");receipts.Add(first);Console.WriteLine($"STAGED catalog #{id}: {first.GetProperty("Id").GetGuid()}");await Task.Delay(3100);
        }
        var after=await Protected();if(before!=after)throw new Exception("Catalog, trips, public KG or old sources changed");
        var sourceInfo=mode is "schema-preview" or "schema-apply" or "policy-preview"?null:await service.Source(default);
        var output=new{Mode=mode,PendingBefore=pending,ProfileVersion=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,ProtectedDataUnchanged=true,Before=before,After=after,Profile=sourceInfo,Receipts=receipts};
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(output,json));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,Receipts=receipts.Count}));
    }
}
