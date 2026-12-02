using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Fixed, source-reviewed data patch. Never infers coordinates, house numbers or access rights.
internal static class CatalogAnchorQualityMaintenance
{
    const string PalaceSource="https://www.dalatpalacehotel.com/en/engwelcome/";
    const string AnaSource="https://anamandara-resort.com/contact-us/";
    static readonly DateOnly Reviewed=new(2026,11,12);
    static readonly Dictionary<int,string> Baseline=new(){[22]="15e5a42dedf940878093ff72ac24b4d4",[23]="70b09be064d74a08b85f54f91e940fe4"};
    public static async Task Run(string mode)
    {
        if(mode is not ("preview" or "apply" or "verify"))throw new ArgumentException("Choose preview/apply/verify");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"SourceReviewedMaintenance"))}};
        var access=new CatalogAccess(http,config);access.RequireEditor();
        var service=new LocationCatalogService(db,access);
        var dir="docs/evidence/kg655-anchor-quality-20261112";Directory.CreateDirectory(dir);
        async Task<LocationCatalogEntry[]> Inventory()=>await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).Where(e=>e.Kind=="hotel" || e.Kind=="transport").OrderBy(e=>e.Id).ToArrayAsync();
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Locations=await db.Locations.AsNoTracking().OrderBy(l=>l.LocationId).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),
            Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(d=>d.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).ToArrayAsync(),
            OtherCatalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Aliases).Where(e=>e.Id!=22 && e.Id!=23).OrderBy(e=>e.Id).ToArrayAsync(),
            Entities=await kg.Entities.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),
            Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync(),
            Versions=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).ToArrayAsync(),
            Runs=await kg.SupplementRuns.AsNoTracking().OrderBy(r=>r.Id).ToArrayAsync(),
            Proposals=await kg.SupplementProposals.AsNoTracking().OrderBy(p=>p.Id).ToArrayAsync()}));
        var before=await Protected();var initial=await Inventory();var changed=new List<int>();Guid? rejection=null;
        bool Applied(LocationCatalogEntry e)=>e.Street==(e.Id==23?"Trần Phú":"Lê Lai") &&
            e.HouseNumber==(e.Id==23?"02":null) && e.SourceUrl==(e.Id==23?PalaceSource:AnaSource) && e.SourceReviewedOn==Reviewed;
        foreach(var id in new[]{22,23})
        {
            var e=initial.Single(e=>e.Id==id);
            if(e.Status!="approved" || !e.IsActive || e.Kind!="hotel" || e.CityKey!="dalat" ||
                !Applied(e) && e.Revision!=Baseline[id])throw new Exception("Catalog differs from reviewed patch baseline: "+id);
        }
        if(mode=="apply")
        {
            // Resolve the actual wrong street proposal before changing the catalog revision.
            // A held source never becomes acceptable merely because an official address was found.
            var proposal=await (from p in kg.SupplementProposals.AsNoTracking() join r in kg.SupplementRuns.AsNoTracking() on p.RunId equals r.Id
                where r.CatalogId==23 && p.State=="held_conflict" orderby r.CreatedAt descending select p).FirstOrDefaultAsync();
            if(proposal!=null)
            {
                var existing=await kg.SupplementFieldDecisions.AsNoTracking().SingleOrDefaultAsync(d=>d.ProposalId==proposal.Id && d.Field=="photon.street");
                if(existing?.Action=="accept")throw new Exception("Street already accepted; requires separate correction workflow");
                if(existing!=null)rejection=existing.BatchId;
                else
                {
                    using var client=new HttpClient();var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(client,config),config);
                    var review=new KgSupplementReview(kg,db,access,previews,config);var p=await review.Preview(proposal.Id);
                    if(p.Fields.Single(f=>f.Field=="photon.street").Proposed!="Hồ Tùng Mậu")throw new Exception("Unexpected source street; stop rather than rejecting unrelated evidence");
                    var receipt=JsonSerializer.SerializeToElement(await review.Decide(new(proposal.Id,p.Token,[new("photon.street","reject")],
                        "Đối chiếu 12/11/2026: website chính thức "+PalaceSource+" ghi 02 Tran Phu. Không dùng đề xuất Hồ Tùng Mậu làm địa chỉ liên hệ; chưa kết luận vị trí cổng hoặc đường tiếp cận.")));
                    rejection=receipt.GetProperty("Id").GetGuid();
                }
            }
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
                db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                foreach(var id in new[]{22,23})
                {
                    var e=await db.LocationCatalogEntries.Include(e=>e.Location).Include(e=>e.Aliases).SingleAsync(e=>e.Id==id);
                    if(Applied(e))continue;
                    if(e.Revision!=Baseline[id] || e.Status!="approved" || !e.IsActive)throw new Exception("Stale anchor patch");
                    var draft=new TravelPlannerAPI.DTOs.CatalogDraft{Name=e.Location.Name,Address=e.Location.Address??"",City=e.City,Kind=e.Kind,Area=e.Area,
                        SuggestedMinutes=e.SuggestedMinutes,HouseNumber=e.HouseNumber,Street=e.Street,Aliases=e.Aliases.Select(a=>a.Name).ToArray(),
                        SourceUrl=e.SourceUrl,SourceReviewedOn=e.SourceReviewedOn,VerificationScope=e.VerificationScope,
                        Latitude=e.Location.Latitude,Longitude=e.Location.Longitude,AccessLatitude=e.AccessLatitude,AccessLongitude=e.AccessLongitude,
                        AccessSourceUrl=e.AccessSourceUrl,AccessReviewedOn=e.AccessReviewedOn,AccessVehicle=e.AccessVehicle,SeedKey=e.SeedKey};
                    draft.HouseNumber=id==23?"02":null;draft.Street=id==23?"Trần Phú":"Lê Lai";
                    draft.SourceUrl=id==23?PalaceSource:AnaSource;draft.SourceReviewedOn=Reviewed;
                    await service.Update(id,new(e.Revision,draft),default);
                    await service.Review(id,new(e.Revision,"approve","Đối chiếu nguồn chính thức ngày 12/11/2026: "+draft.SourceUrl+". Bổ sung địa chỉ có cấu trúc; giữ tên, địa chỉ đầy đủ và tọa độ cũ; không xác minh lại tọa độ/cổng/giờ/giá."),default);
                }
                await tx.CommitAsync();
            });
            changed.AddRange(initial.Where(e=>e.Id is 22 or 23 && !Applied(e)).Select(e=>e.Id));
        }
        var final=await Inventory();var after=await Protected();if(before!=after)throw new Exception("Protected data changed");
        var search=await service.Search("02 Trần Phú","Đà Lạt",10,default);
        if(mode is "apply" or "verify")
        {
            if(!final.Where(e=>e.Id is 22 or 23).All(Applied) || !search.Any(e=>e.CatalogId==23))throw new Exception("Anchor patch/search not verified");
        }
        var result=new{Mode=mode,ReviewedOn=Reviewed,ProtectedDataUnchanged=true,Before=before,After=after,ChangedCatalogIds=changed,RejectedStreetBatch=rejection,
            PalaceAddressSearchIds=search.Select(r=>r.CatalogId).ToArray(),
            Inventory=final.Select(e=>new{e.Id,e.Location.Name,e.Kind,e.Status,e.HouseNumber,e.Street,e.SourceUrl,e.SourceReviewedOn,
                HasRepresentativeCoordinate=e.Location.Latitude.HasValue && e.Location.Longitude.HasValue,
                Action=e.Id==22?"Official street known; house number remains unknown":e.Id==23?"Official 02 Tran Phu; Photon conflicting street not adopted":e.Id==24?"Archived generic hostel; do not restore or merge branches":e.Id is 32 or 33?"Keep branch identities separate; prioritize fresh branch evidence":"Keep existing sourced address"}),
            Proposed=mode=="preview"?new[]{new{CatalogId=22,HouseNumber=(string?)null,Street="Lê Lai",Source=AnaSource},new{CatalogId=23,HouseNumber=(string?)"02",Street="Trần Phú",Source=PalaceSource}}:null};
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,ChangedCatalogIds=changed,RejectedStreetBatch=rejection,ProtectedDataUnchanged=true,PalaceSearchMatched=search.Any(r=>r.CatalogId==23),ActiveAnchors=final.Count(e=>e.Status=="approved" && e.IsActive)}));
    }
}
