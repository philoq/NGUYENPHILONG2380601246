using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressDiscoveryMaintenance
{
    public static async Task Run(string mode)
    {
        if(mode is not ("schema-preview" or "schema-apply" or "live" or "queue" or "sample" or "verify" or "form-verify" or "adapter-live" or "corroboration-live"))throw new ArgumentException("Unknown discovery mode");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>{s.MigrationsHistoryTable("__KgMigrationsHistory");s.EnableRetryOnFailure();}).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AddressDiscoveryMaintenance"))}},config);access.RequireEditor();
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),
            Locations=await db.Locations.AsNoTracking().OrderBy(e=>e.LocationId).ToArrayAsync(),
            Audits=await db.LocationCatalogAudits.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(e=>e.ItineraryId).ToArrayAsync(),Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(e=>e.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Tasks=await kg.PlaceQualityTasks.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Attempts=await kg.PlaceQualityAttempts.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Runs=await kg.SupplementRuns.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Proposals=await kg.SupplementProposals.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Decisions=await kg.SupplementFieldDecisions.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Reviews=await kg.SupplementReviewBatches.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync()}));
        var before=await Protected();var pending=(await kg.Database.GetPendingMigrationsAsync()).ToArray();
        if(pending.Any(m=>m!="20261112070000_KgAddressDiscovery"))throw new Exception("Unrelated migration pending");
        if(mode=="schema-apply")await kg.Database.MigrateAsync();
        object? result=null;object? replay=null;object? history=null;object? historyMetadata=null;object? queue=null;object? sourceRegistry=null;object? sample=null;object? proposalPreview=null;object? proposalForms=null;
        if(mode is "live" or "queue" or "sample" or "verify" or "form-verify" or "adapter-live" or "corroboration-live")
        {
            if(pending.Length>0)throw new Exception("Apply reviewed discovery schema first");
            using var http=new HttpClient(AddressSourceClient.CreateHandler());using var osmHttp=new HttpClient();
            var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(osmHttp,config),config);
            var staging=new KgSupplementStaging(kg,db,access,previews,config);
            var service=new KgAddressDiscovery(db,kg,access,new AddressSourceClient(http,config),previews,staging,config);
            var existing=await kg.AddressDiscoveryRuns.AsNoTracking().OrderBy(r=>r.Id).ToArrayAsync();
            if(mode is "adapter-live" or "corroboration-live")result=await service.Run(new([2,6]));
            queue=await service.Queue();sourceRegistry=await service.Sources();
            if(mode=="sample")
            {
                var q=JsonSerializer.SerializeToElement(queue);var selected=q.GetProperty("Items").EnumerateArray().Where(c=>c.GetProperty("Due").GetBoolean()).Take(10).Select(c=>c.GetProperty("CatalogId").GetInt32()).ToArray();
                var batches=new List<object>();
                foreach(var chunk in selected.Chunk(3))batches.Add(await service.Run(new(chunk)));
                var oldIdsForSample=existing.Select(r=>r.Id).ToArray();var added=await kg.AddressDiscoveryRuns.AsNoTracking().Where(r=>!oldIdsForSample.Contains(r.Id)).ToArrayAsync();
                var bodies=added.Select(r=>JsonSerializer.Deserialize<KgAddressDiscoveryBody>(r.PayloadJson)!).ToArray();
                if(added.Length!=selected.Length || !added.Select(r=>r.CatalogId).Order().SequenceEqual(selected.Order()))throw new Exception("Sample scope changed");
                sample=new{Requested=10,SelectedCatalogIds=selected,Batches=batches,NewReceipts=added.Length,
                    WithExtractedFacts=bodies.Count(b=>b.Sources.Length>0),WithAddressFacts=bodies.Count(b=>b.Sources.Any(s=>s.Role=="reported_address")),
                    WithApproachFacts=bodies.Count(b=>b.Sources.Any(s=>s.Role=="approach_road_reference")),States=added.GroupBy(r=>r.State).ToDictionary(g=>g.Key,g=>g.Count()),
                    ManualAccuracyNotMeasured=true,Rows=added.OrderBy(r=>r.CatalogId).Select(r=>new{r.CatalogId,r.Id,r.State,Body=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(r.PayloadJson)})};
                queue=await service.Queue();
            }
            if(mode=="live")
            {
                result=await service.Run(new([8,40]));var count=await kg.AddressDiscoveryRuns.CountAsync();replay=await service.Run(new([8,40]));
                if(count!=await kg.AddressDiscoveryRuns.CountAsync() || !JsonSerializer.SerializeToElement(replay).GetProperty("Results").EnumerateArray().All(r=>r.GetProperty("Reused").GetBoolean()))throw new Exception("Duplicate discovery run");
            }
            history=await service.History();
            proposalPreview=await service.ProposalPreview();
            if(mode=="corroboration-live")
            {
                var summary=(AddressProposalSummary)proposalPreview;
                var forms=new List<AddressProposalForm>();
                foreach(var item in summary.Items.Where(i=>new[]{2,6}.Contains(i.CatalogId) && i.Group=="review"))forms.Add(await service.ProposalForm(item.RunId));
                proposalForms=forms;
            }
            if(mode=="form-verify")
            {
                var summary=(AddressProposalSummary)proposalPreview;
                var forms=new List<AddressProposalForm>();
                foreach(var item in summary.Items.Where(i=>i.Group=="review"))forms.Add(await service.ProposalForm(item.RunId));
                if(forms.Any(f=>f.Before.Name!=f.Draft.Name || f.Before.Latitude!=f.Draft.Latitude || f.Before.Longitude!=f.Draft.Longitude || f.Before.AccessLatitude!=f.Draft.AccessLatitude || f.Before.AccessLongitude!=f.Draft.AccessLongitude))throw new Exception("Unrelated field changed in form");
                var blocked=new List<int>();
                foreach(var item in summary.Items.Where(i=>i.Group!="review"))
                {
                    try{await service.ProposalForm(item.RunId);}catch(InvalidOperationException){blocked.Add(item.CatalogId);continue;}
                    throw new Exception("Held or incomplete source loaded into form");
                }
                proposalForms=new{Forms=forms,BlockedCatalogIds=blocked,UnrelatedFieldsPreserved=true};
            }
            var latestView=JsonSerializer.SerializeToElement(history);var allView=JsonSerializer.SerializeToElement(await service.History(history:true));
            if(latestView.GetProperty("Total").GetInt32()!=latestView.GetProperty("CurrentPlaces").GetInt32() || latestView.GetProperty("Items").EnumerateArray().Select(r=>r.GetProperty("CatalogId").GetInt32()).Distinct().Count()!=latestView.GetProperty("Items").GetArrayLength())throw new Exception("Latest view duplicates places");
            historyMetadata=new{Total=allView.GetProperty("Total").GetInt32(),History=allView.GetProperty("History").GetBoolean(),PageIds=allView.GetProperty("Items").EnumerateArray().Select(r=>r.GetProperty("Id").GetGuid()).ToArray()};
            var oldIds=existing.Select(r=>r.Id).ToArray();
            var unchanged=await kg.AddressDiscoveryRuns.AsNoTracking().Where(r=>oldIds.Contains(r.Id)).OrderBy(r=>r.Id).ToArrayAsync();
            if(JsonSerializer.Serialize(existing)!=JsonSerializer.Serialize(unchanged))throw new Exception("Existing discovery history changed");
        }
        var after=await Protected();if(before!=after)throw new Exception("Protected data changed");
        var report=new{Mode=mode,PendingBefore=pending,ProtectedDataUnchanged=true,Before=before,After=after,Result=result,Replay=replay,History=history,AllHistory=historyMetadata,Queue=queue,Registry=sourceRegistry,Sample=sample,ProposalPreview=proposalPreview,ProposalForms=proposalForms,AutomaticWrite=false};
        var dir=mode=="corroboration-live"?"docs/evidence/kg6521-corroboration-20261115":mode=="adapter-live"?"docs/evidence/kg6520-source-adapters-20261114":mode=="form-verify"?"docs/evidence/kg6517-address-form-20261112":"docs/evidence/kg6515-source-registry-20261112";Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
