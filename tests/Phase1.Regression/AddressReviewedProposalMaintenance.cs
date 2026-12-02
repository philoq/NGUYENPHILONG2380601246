using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Explicit eight-place batch authorized in chat. No expansion to other ready places.
internal static class AddressReviewedProposalMaintenance
{
    const string Dir="docs/evidence/kg6519-reviewed-addresses-20261112";
    static readonly int[] Ids=[27,3,7,10,11,36,38,39];
    sealed record CheckedForm(AddressProposalForm Form,AddressSourceFact LiveSource);
    sealed record Manifest(DateTime CheckedAt,string ProtectedHash,CheckedForm[] Items);
    public static async Task Run(string mode,bool marketOnly=false)
    {
        var ids=marketOnly?new[]{2}:Ids;
        var dir=marketOnly?"docs/evidence/kg6522-market-acceptance-20261115":Dir;
        if(mode is not ("preview" or "apply" or "verify"))throw new ArgumentException("Choose preview/apply/verify");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AuthorizedAddressBatch"))}},config);access.RequireEditor();
        using var http=new HttpClient(AddressSourceClient.CreateHandler());using var osmHttp=new HttpClient();
        var client=new AddressSourceClient(http,config);var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(osmHttp,config),config);
        var discovery=new KgAddressDiscovery(db,kg,access,client,previews,new KgSupplementStaging(kg,db,access,previews,config),config);
        var catalog=new LocationCatalogService(db,access,addressProposals:discovery);
        var oldAudits=await db.LocationCatalogAudits.AsNoTracking().Select(a=>a.Id).ToArrayAsync();
        var locationIds=await db.LocationCatalogEntries.AsNoTracking().Where(e=>ids.Contains(e.Id)).Select(e=>e.LocationId).ToArrayAsync();
        async Task<string> Protected()
        {
            var locations=JsonSerializer.SerializeToNode(await db.Locations.AsNoTracking().OrderBy(l=>l.LocationId).ToArrayAsync())!.AsArray();
            foreach(var n in locations)if(locationIds.Contains(n!["LocationId"]!.GetValue<int>()))n["Address"]=null;
            var catalogRows=JsonSerializer.SerializeToNode(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync())!.AsArray();
            foreach(var n in catalogRows)
            {
                if(!ids.Contains(n!["Id"]!.GetValue<int>()))continue;
                foreach(var field in new[]{"HouseNumber","Street","SearchText","Status","IsActive","SourceUrl","VerificationScope","SourceReviewedOn","ApprovedBy","ApprovedAt","UpdatedAt","Revision"})n.AsObject().Remove(field);
                var aliases=n["Aliases"]!.AsArray().Select(a=>new{N=a!["Name"]!.GetValue<string>(),K=a["NormalizedName"]!.GetValue<string>()}).OrderBy(a=>a.N,StringComparer.Ordinal).ToArray();
                n["Aliases"]=JsonSerializer.SerializeToNode(aliases);
            }
            return KgOntology.Hash(JsonSerializer.Serialize(new{Locations=locations,Catalog=catalogRows,
                ExistingAudits=await db.LocationCatalogAudits.AsNoTracking().Where(a=>oldAudits.Contains(a.Id)).OrderBy(a=>a.Id).ToArrayAsync(),
                Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(a=>a.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync(),
                Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),
                Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync(),
                Runs=await kg.SupplementRuns.AsNoTracking().OrderBy(r=>r.Id).ToArrayAsync(),Proposals=await kg.SupplementProposals.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync(),
                Decisions=await kg.SupplementFieldDecisions.AsNoTracking().OrderBy(d=>d.Id).ToArrayAsync(),Discovery=await kg.AddressDiscoveryRuns.AsNoTracking().OrderBy(r=>r.Id).ToArrayAsync(),
                Tasks=await kg.PlaceQualityTasks.AsNoTracking().OrderBy(t=>t.Id).ToArrayAsync(),Attempts=await kg.PlaceQualityAttempts.AsNoTracking().OrderBy(t=>t.Id).ToArrayAsync()}));
        }
        Directory.CreateDirectory(dir);var before=await Protected();Manifest manifest;
        if(mode=="preview")
        {
            var summary=await discovery.ProposalPreview();var items=new List<CheckedForm>();
            foreach(var id in ids)
            {
                var item=summary.Items.Single(i=>i.CatalogId==id);
                if(item.Group!="review")throw new Exception("Place is not ready for reviewed batch: "+id);
                var form=await discovery.ProposalForm(item.RunId);
                var fetched=await client.Fetch(form.Source.Url,default);
                if(fetched.Html==null)throw new Exception("Source unavailable: "+id+" "+fetched.Error);
                if(form.BranchConfirmationRequired)throw new Exception("This reviewed batch cannot assert a branch identity");
                var live=marketOnly?AddressSourceParser.MarketRegister(fetched.Html,form.Draft.Name,fetched.FetchedAt):AddressSourceParser.Tourism(fetched.Html,form.Source.Url,form.Draft.Name,fetched.FetchedAt);
                if(live==null || !KgSupplementDifferences.Equal("photon.street",live.Street,form.Source.Street) ||
                    (live.HouseNumber!=null || form.Source.HouseNumber!=null) && !KgSupplementDifferences.Equal("photon.housenumber",live.HouseNumber,form.Source.HouseNumber) ||
                    LocationCatalogService.Key(live.Address)!=LocationCatalogService.Key(form.Source.Address))throw new Exception("Live address no longer agrees: "+id);
                items.Add(new(form,live));
            }
            manifest=new(DateTime.UtcNow,before,items.ToArray());
            await File.WriteAllTextAsync(dir+"/manifest.json",JsonSerializer.Serialize(manifest,new JsonSerializerOptions{WriteIndented=true}));
            if(before!=await Protected())throw new Exception("Preview changed protected data");
            Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,Verified=items.Count,Ids=ids,ProtectedDataUnchanged=true,Forms=items.Select(i=>new{i.Form.CatalogId,i.Form.AddressPreserved,i.Form.Revision,i.Form.RunId,Address=i.Form.Draft.Address,Source=i.LiveSource.Url})}));return;
        }
        manifest=JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(dir+"/manifest.json"))!;
        if(!manifest.Items.Select(i=>i.Form.CatalogId).SequenceEqual(ids))throw new Exception("Manifest scope mismatch");
        var summaryBefore=await discovery.ProposalPreview();var already=ids.All(id=>summaryBefore.Items.Any(i=>i.CatalogId==id && i.Group=="applied" && i.Reasons.Contains("applied_approved") && manifest.Items.Any(m=>m.Form.RunId==i.RunId)));
        var changed=new List<int>();
        if(mode=="apply" && !already)
        {
            if(manifest.CheckedAt<DateTime.UtcNow.AddHours(-1) || manifest.CheckedAt>DateTime.UtcNow || manifest.ProtectedHash!=before)throw new Exception("Stale source review or protected baseline");
            // One main-DB transaction; each entry still uses Update + Review and its own audits.
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                db.ChangeTracker.Clear();changed.Clear();
                await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                foreach(var item in manifest.Items)
                {
                    var current=await discovery.ProposalForm(item.Form.RunId);
                    if(current.Revision!=item.Form.Revision || JsonSerializer.Serialize(current.Draft)!=JsonSerializer.Serialize(item.Form.Draft))throw new Exception("Stale catalog form: "+current.CatalogId);
                    await catalog.Update(current.CatalogId,new(current.Revision,current.Draft,current.RunId,true),default);
                    var e=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==current.CatalogId);
                    var note=$"Trợ lý đối chiếu theo yêu cầu người dùng ngày {DateTime.UtcNow:yyyy-MM-dd}: {current.Source.Url}; biên bản {current.RunId}; hash tải lại {item.LiveSource.DocumentHash}. Chỉ duyệt địa chỉ; giữ tọa độ và các mâu thuẫn nguồn khác, chưa xác nhận giờ/giá/cổng vào.";
                    await catalog.Review(e.Id,new(e.Revision,"approve",note),default);changed.Add(e.Id);
                }
                if(before!=await Protected())throw new Exception("Protected data changed; rollback batch");
                await tx.CommitAsync();
            });
        }
        var final=await discovery.ProposalPreview();
        if(!ids.All(id=>final.Items.Any(i=>i.CatalogId==id && i.Group=="applied" && i.Reasons.Contains("applied_approved"))))throw new Exception("Batch has not been fully applied and approved");
        var searches=new Dictionary<int,int[]>();
        foreach(var item in manifest.Items)
        {
            var q=item.Form.Draft.HouseNumber is string house?house+" "+item.Form.Draft.Street:item.Form.Draft.Name;
            searches[item.Form.CatalogId]=(await catalog.Search(q,"Đà Lạt",20,default)).Select(r=>r.CatalogId).ToArray();
            if(!searches[item.Form.CatalogId].Contains(item.Form.CatalogId))throw new Exception("Search failed: "+item.Form.CatalogId);
        }
        if(before!=await Protected())throw new Exception("Protected data changed");
        var report=new{Mode=mode,ChangedCatalogIds=changed,AlreadyApplied=already,ProtectedDataUnchanged=true,ProtectedBefore=before,ProtectedAfter=await Protected(),Searches=searches,Summary=final,
            NewAudits=await db.LocationCatalogAudits.AsNoTracking().Where(a=>!oldAudits.Contains(a.Id)).OrderBy(a=>a.Id).ToArrayAsync()};
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,ChangedCatalogIds=changed,AlreadyApplied=already,ProtectedDataUnchanged=true,Searches=searches,Counts=final.Counts}));
    }
}
