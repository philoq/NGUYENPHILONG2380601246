using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Fixed branch-specific source review, not an automatic merge or freshness assertion.
internal static class LeuleuBranchMaintenance
{
    const string Rule="kg656-leuleu-branch-review-20261112-v1";
    static readonly DateOnly Reviewed=new(2026,11,12);
    static readonly Dictionary<int,(string Revision,string House,string Street,string Url,string Note)> Plans=new()
    {
        [32]=("18aeb88f0ec646e89455cd84f685a620","38/7","Ba Tháng Hai","https://dalat.vn/en/leuleuhostel",
            "Cổng du lịch hiển thị 38/7 Ba Tháng Hai. Nguồn Hotels.com hiển thị 38/7A: https://www.hotels.com/ho624164992/leuleu-hostel-da-lat-vietnam/. Chưa kết luận hai số nhà tương đương; giữ nguyên 38/7 và dấu /, không thêm alias 38/7A. Ngày cập nhật nguồn chưa rõ; chưa xác nhận cơ sở còn hoạt động."),
        [33]=("db33ba4871724949a6f8e473d66967f0","153","Phan Đình Phùng","https://www.sembo.com/places/da-lat-vietnam/hotels/714416/leuleu-hostel-2",
            "Trang Sembo liệt kê LeuLeu Hostel 2 tại 153 Phan Dinh Phung Street; điểm đại diện N 11.946194 E 108.434758 khớp dữ liệu cũ. Đây là nguồn đặt phòng, không phải website chủ cơ sở; ngày cập nhật chưa rõ. Không xác nhận hoạt động, giá, giờ nhận/trả phòng, chỗ trống hoặc cổng vào; không ghép với chi nhánh Ba Tháng Hai.")
    };
    public static async Task Run(string mode)
    {
        if(mode is not ("preview" or "apply" or "verify"))throw new ArgumentException("Choose preview/apply/verify");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection"),s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],Rule))}},config);access.RequireEditor();
        var service=new LocationCatalogService(db,access);var dir="docs/evidence/kg656-leuleu-20261112";Directory.CreateDirectory(dir);
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{
            Locations=await db.Locations.AsNoTracking().OrderBy(x=>x.LocationId).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(x=>x.ItineraryId).ToArrayAsync(),
            Activities=await db.ItineraryDestinations.AsNoTracking().OrderBy(x=>x.DestinationId).ToArrayAsync(),
            Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            OtherCatalog=await db.LocationCatalogEntries.AsNoTracking().Include(x=>x.Aliases).Where(x=>x.Id!=32 && x.Id!=33).OrderBy(x=>x.Id).ToArrayAsync(),
            Entities=await kg.Entities.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
            Sources=await kg.DocumentVersions.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),Links=await kg.SourceLinks.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync()}));
        bool Applied(LocationCatalogEntry e)=>e.SourceUrl==Plans[e.Id].Url && e.SourceReviewedOn==Reviewed;
        var before=await Protected();var changed=new List<int>();
        var initial=await db.LocationCatalogEntries.AsNoTracking().Where(e=>e.Id==32 || e.Id==33).ToArrayAsync();
        foreach(var e in initial)
            if(e.Status!="approved" || !e.IsActive || e.Kind!="hotel" || e.CityKey!="dalat" || e.HouseNumber!=Plans[e.Id].House || e.Street!=Plans[e.Id].Street || !Applied(e) && e.Revision!=Plans[e.Id].Revision)
                throw new Exception("Branch differs from reviewed baseline: "+e.Id);
        if(initial.Length!=2)throw new Exception("Expected exactly two reviewed branches");
        if(mode=="apply")await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            foreach(var id in new[]{32,33})
            {
                var e=await db.LocationCatalogEntries.Include(e=>e.Location).Include(e=>e.Aliases).SingleAsync(e=>e.Id==id);if(Applied(e))continue;
                if(e.Revision!=Plans[id].Revision || e.Status!="approved" || !e.IsActive)throw new Exception("Stale branch source review");
                var d=new CatalogDraft{Name=e.Location.Name,Address=e.Location.Address??"",City=e.City,Kind=e.Kind,Area=e.Area,SuggestedMinutes=e.SuggestedMinutes,
                    HouseNumber=e.HouseNumber,Street=e.Street,Aliases=e.Aliases.Select(a=>a.Name).ToArray(),SourceUrl=Plans[id].Url,SourceReviewedOn=Reviewed,
                    VerificationScope=e.VerificationScope,Latitude=e.Location.Latitude,Longitude=e.Location.Longitude,AccessLatitude=e.AccessLatitude,AccessLongitude=e.AccessLongitude,
                    AccessSourceUrl=e.AccessSourceUrl,AccessReviewedOn=e.AccessReviewedOn,AccessVehicle=e.AccessVehicle,SeedKey=e.SeedKey};
                await service.Update(id,new(e.Revision,d),default);
                await service.Review(id,new(e.Revision,"approve",Rule+". Đọc nguồn tham khảo ngày 12/11/2026, không phải ngày nguồn có hiệu lực. "+Plans[id].Note),default);
            }
            await tx.CommitAsync();
        });
        if(mode=="apply")changed.AddRange(initial.Where(e=>!Applied(e)).Select(e=>e.Id));
        var a=await service.Search("38/7 Ba Tháng Hai","Đà Lạt",20,default);var b=await service.Search("153 Phan Đình Phùng","Đà Lạt",20,default);
        var near=await service.Search("38/7A Ba Tháng Hai","Đà Lạt",20,default);var brand=await service.Search("Leuleu","Đà Lạt",20,default);
        if(a.Count!=1 || a[0].CatalogId!=32 || b.Count!=1 || b[0].CatalogId!=33 || near.Any(r=>r.CatalogId==32) || !new[]{32,33}.All(id=>brand.Any(r=>r.CatalogId==id)) || brand.Any(r=>r.CatalogId==24))throw new Exception("Branch/slash/suffix isolation failed");
        var bindings=await new PlannerPlaceBinding(db).ResolveInput(new(){Destination="Đà Lạt",AccommodationCatalogId=33});
        if(bindings.Single().CatalogId!=33 || bindings.Single().Address!=b[0].Address)throw new Exception("Wrong branch selected for planning");
        var final=await db.LocationCatalogEntries.AsNoTracking().Where(e=>e.Id==32 || e.Id==33).ToArrayAsync();
        if(mode is "apply" or "verify" && !final.All(Applied))throw new Exception("Source metadata not applied");
        var after=await Protected();if(before!=after)throw new Exception("Protected data changed");
        var report=new{Rule,Mode=mode,ChangedCatalogIds=changed,ProtectedDataUnchanged=true,Before=before,After=after,
            SearchChecks=new{Address32=a.Select(x=>x.CatalogId),Address33=b.Select(x=>x.CatalogId),UnconfirmedSuffixRejected=!near.Any(x=>x.CatalogId==32),Brand=brand.Select(x=>x.CatalogId),PlanningCatalogId=bindings.Single().CatalogId},
            Sources=Plans.Select(p=>new{CatalogId=p.Key,SourceUrl=p.Value.Url,ReviewedOn=Reviewed,SourceUpdatedAt=(string?)null,FreshLiveVerification=false,p.Value.Note}),
            Remaining="38/7 versus 38/7A unresolved; direct operator evidence for branch 2 and current activity of both branches unavailable. No coordinates, hours, rates or entrances promoted."};
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,ChangedCatalogIds=changed,ProtectedDataUnchanged=true,BranchSearchChecksPassed=true,UnconfirmedSuffixRejected=true,GenericArchivedEntryExcluded=true}));
    }
}
