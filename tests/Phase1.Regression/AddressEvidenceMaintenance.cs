using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Bounded human-reviewed address correction; no crawling, coordinate inference or KG publication.
internal static class AddressEvidenceMaintenance
{
    record Patch(int Id, string Baseline, string Address, string? House, string Street, string Source, string Note);
    static readonly DateOnly Reviewed = new(2026, 11, 12);
    static readonly Patch[] Patches = [
        new(4, "9869bfc54de340e2a57fb0cda656887c", "1 Ngô Quyền, Phường Cam Ly - Đà Lạt, Tỉnh Lâm Đồng", "1", "Ngô Quyền",
            "https://visitlamdong.vn/vi/nhathodomainedem", "Địa chỉ ở phần giới thiệu là 1 Ngô Quyền. Đồi Mai Anh là mô tả đồi, không dùng thay tên đường liên hệ."),
        new(5, "40dba18de0b543fe8d2cbcc0c656575d", "6 Khu Hòa Bình, Phường Xuân Hương - Đà Lạt, Tỉnh Lâm Đồng", "6", "Khu Hòa Bình",
            "https://visitlamdong.vn/vi/caphetungdl", "Địa chỉ đầu trang là 6 Khu Hòa Bình; không lấy địa chỉ đơn vị xuất bản ở chân trang. Chưa nhập giờ/giá."),
        new(37, "9184385fd9544b60929e0b96acbca38f", "Trần Phú, Đà Lạt, Lâm Đồng", null, "Trần Phú",
            "https://visitlamdong.vn/vi/nhathoconga", "Chỉ duyệt tới cấp đường. Visitlamdong và bài giới thiệu giáo phận ghi 17; danh bạ giáo phận ghi 15 Trần Phú. Số nhà chưa xác định; chưa phân biệt cổng/văn phòng. Xem docs/KG-6-5-10-DOI-CHIEU-DIA-CHI.md.")
    ];

    public static async Task Run(string mode)
    {
        if (mode is not ("preview" or "apply" or "verify")) throw new ArgumentException("Choose preview/apply/verify");
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        var connection = config.GetConnectionString("DefaultConnection");
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection, s => s.EnableRetryOnFailure()).Options);
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection, s => s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if (db.Database.GetDbConnection().Database != "TravelPlannerDB" || !await db.Users.AnyAsync(u => u.UserId == 1 && u.Username == "longnqq"))
            throw new Exception("Unexpected database/editor");
        var access = new CatalogAccess(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1")], "SourceReviewedMaintenance")) } }, config);
        access.RequireEditor();
        var service = new LocationCatalogService(db, access);
        int[] ids = Patches.Select(p => p.Id).ToArray();
        async Task<LocationCatalogEntry[]> Inventory() => await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location).Include(e => e.Aliases).Where(e => ids.Contains(e.Id)).OrderBy(e => e.Id).ToArrayAsync();
        var initial = await Inventory();
        if (initial.Length != ids.Length) throw new Exception("Missing reviewed catalog entries");
        bool Applied(LocationCatalogEntry e, Patch p) => e.Location.Address == p.Address && e.HouseNumber == p.House && e.Street == p.Street &&
            e.SourceUrl == p.Source && e.SourceReviewedOn == Reviewed && e.VerificationScope == "name_address" && e.Status == "approved" && e.IsActive;
        foreach (var p in Patches)
        {
            var e = initial.Single(e => e.Id == p.Id);
            if (e.Status != "approved" || !e.IsActive || e.CityKey != "dalat" || !Applied(e, p) && e.Revision != p.Baseline)
                throw new Exception("Stale address evidence baseline: " + p.Id);
        }
        var locationIds = initial.Select(e => e.LocationId).ToHashSet();
        var oldDecisionIds = await kg.SupplementFieldDecisions.AsNoTracking().Select(d => d.Id).ToArrayAsync();
        var oldAuditIds = await db.LocationCatalogAudits.AsNoTracking().Select(a => a.Id).ToArrayAsync();
        async Task<string> Protected()
        {
            var locations = JsonSerializer.SerializeToNode(await db.Locations.AsNoTracking().OrderBy(l => l.LocationId).ToArrayAsync())!.AsArray();
            // Only these three shared Location.Address values may change. Every other location field is protected.
            foreach (var n in locations) if (locationIds.Contains(n!["LocationId"]!.GetValue<int>())) n["Address"] = null;
            return KgOntology.Hash(JsonSerializer.Serialize(new {
                Locations = locations,
                Trips = await db.Itineraries.AsNoTracking().OrderBy(t => t.ItineraryId).ToArrayAsync(),
                Activities = await db.ItineraryDestinations.AsNoTracking().OrderBy(d => d.DestinationId).ToArrayAsync(),
                Snapshots = await db.PlanSnapshots.AsNoTracking().OrderBy(s => s.Id).ToArrayAsync(),
                OtherCatalog = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Aliases).Where(e => !ids.Contains(e.Id)).OrderBy(e => e.Id).ToArrayAsync(),
                ExistingAudits = await db.LocationCatalogAudits.AsNoTracking().Where(a => oldAuditIds.Contains(a.Id)).OrderBy(a => a.Id).ToArrayAsync(),
                Entities = await kg.Entities.AsNoTracking().OrderBy(e => e.Id).ToArrayAsync(),
                Assertions = await kg.Assertions.AsNoTracking().OrderBy(a => a.Id).ToArrayAsync(),
                Versions = await kg.DocumentVersions.AsNoTracking().OrderBy(v => v.Id).ToArrayAsync(),
                Runs = await kg.SupplementRuns.AsNoTracking().OrderBy(r => r.Id).ToArrayAsync(),
                Proposals = await kg.SupplementProposals.AsNoTracking().OrderBy(p => p.Id).ToArrayAsync(),
                ExistingDecisions = await kg.SupplementFieldDecisions.AsNoTracking().Where(d => oldDecisionIds.Contains(d.Id)).OrderBy(d => d.Id).ToArrayAsync()
            }));
        }
        var before = await Protected();
        var changed = new List<int>();
        Guid? rejection = null;
        if (mode == "apply")
        {
            // Resolve the incompatible street while its original catalog revision is still current.
            var proposal = await (from p in kg.SupplementProposals.AsNoTracking() join r in kg.SupplementRuns.AsNoTracking() on p.RunId equals r.Id
                where r.CatalogId == 4 && r.CatalogRevision == Patches[0].Baseline && p.State == "pending_review"
                orderby r.CreatedAt descending select p).FirstOrDefaultAsync();
            if (proposal != null)
            {
                var decision = await kg.SupplementFieldDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.ProposalId == proposal.Id && d.Field == "photon.street");
                if (decision?.Action == "accept") throw new Exception("Incompatible street already accepted; requires separate correction");
                if (decision != null) rejection = decision.BatchId;
                else
                {
                    if (Applied(initial.Single(e => e.Id == 4), Patches[0])) throw new Exception("Old source lacks decision; do not force stale review");
                    using var client = new HttpClient();
                    var previews = new KgOsmSupplement(db, kg, access, new OsmSupplementClient(client, config), config);
                    var review = new KgSupplementReview(kg, db, access, previews, config);
                    var preview = await review.Preview(proposal.Id);
                    if (preview.Fields.Single(f => f.Field == "photon.street").Proposed != "Đồi Mai Anh") throw new Exception("Unexpected source street");
                    var receipt = JsonSerializer.SerializeToElement(await review.Decide(new(proposal.Id, preview.Token, [new("photon.street", "reject")],
                        "Đối chiếu 12/11/2026: https://visitlamdong.vn/vi/nhathodomainedem ghi 1 Ngô Quyền; Đồi Mai Anh là mô tả đồi, chưa đủ bằng chứng dùng làm tên đường liên hệ. Giữ tọa độ; không kết luận về cổng vào.")));
                    rejection = receipt.GetProperty("Id").GetGuid();
                }
            }
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                foreach (var p in Patches)
                {
                    var e = await db.LocationCatalogEntries.Include(e => e.Location).Include(e => e.Aliases).SingleAsync(e => e.Id == p.Id);
                    if (Applied(e, p)) continue;
                    if (e.Revision != p.Baseline || e.Status != "approved" || !e.IsActive) throw new Exception("Stale patch: " + p.Id);
                    var d = new CatalogDraft { Name=e.Location.Name, Address=p.Address, City=e.City, Kind=e.Kind, Area=e.Area,
                        SuggestedMinutes=e.SuggestedMinutes, HouseNumber=p.House, Street=p.Street, Aliases=e.Aliases.Select(a=>a.Name).ToArray(),
                        SourceUrl=p.Source, SourceReviewedOn=Reviewed, VerificationScope="name_address", Latitude=e.Location.Latitude, Longitude=e.Location.Longitude,
                        AccessLatitude=e.AccessLatitude, AccessLongitude=e.AccessLongitude, AccessSourceUrl=e.AccessSourceUrl,
                        AccessReviewedOn=e.AccessReviewedOn, AccessVehicle=e.AccessVehicle, SeedKey=e.SeedKey };
                    await service.Update(p.Id, new(e.Revision, d), default);
                    await service.Review(p.Id, new(e.Revision, "approve", "Đối chiếu địa chỉ ngày 12/11/2026: " + p.Source + ". " + p.Note + " Giữ nguyên tên và tọa độ; chưa xác minh giờ, giá, cổng vào hoặc tuyến."), default);
                }
                if (before != await Protected()) throw new Exception("Protected data changed; rollback address transaction");
                await tx.CommitAsync();
            });
            changed.AddRange(initial.Where(e => !Applied(e, Patches.Single(p => p.Id == e.Id))).Select(e => e.Id));
        }
        var final = await Inventory();
        var after = await Protected();
        if (before != after) throw new Exception("Protected data changed");
        foreach (var e in final)
        {
            var old = initial.Single(o => o.Id == e.Id);
            if (!e.Aliases.Select(a => a.Name).Order().SequenceEqual(old.Aliases.Select(a => a.Name).Order())) throw new Exception("Aliases changed");
            if (e.Area != old.Area || e.Kind != old.Kind || e.SuggestedMinutes != old.SuggestedMinutes || e.SeedKey != old.SeedKey || e.CoordinateStatus != old.CoordinateStatus ||
                e.AccessLatitude != old.AccessLatitude || e.AccessLongitude != old.AccessLongitude || e.AccessSourceUrl != old.AccessSourceUrl || e.AccessReviewedOn != old.AccessReviewedOn || e.AccessVehicle != old.AccessVehicle)
                throw new Exception("Unexpected catalog change");
        }
        var queries = new[] { "1 Ngô Quyền", "6 Khu Hòa Bình", "Nhà thờ chính tòa", "15 Trần Phú", "17 Trần Phú" };
        var searches = new Dictionary<string, int[]>();
        foreach (var q in queries) searches[q] = (await service.Search(q, "Đà Lạt", 20, default)).Select(r => r.CatalogId).ToArray();
        if (mode is "apply" or "verify")
        {
            if (!Patches.All(p => Applied(final.Single(e => e.Id == p.Id), p)) || !searches[queries[0]].Contains(4) || !searches[queries[1]].Contains(5) ||
                !searches[queries[2]].Contains(37) || searches[queries[3]].Contains(37) || searches[queries[4]].Contains(37)) throw new Exception("Address/search verification failed");
        }
        var dir = "docs/evidence/kg6510-address-evidence-20261112";
        Directory.CreateDirectory(dir);
        var result = new { Mode=mode, ReviewedOn=Reviewed, ChangedCatalogIds=changed, RejectedStreetBatch=rejection, ProtectedDataUnchanged=true,
            ProtectedBefore=before, ProtectedAfter=after, Sources=Patches, Searches=searches,
            Before=initial, After=final,
            NewAudits=await db.LocationCatalogAudits.AsNoTracking().Where(a=>!oldAuditIds.Contains(a.Id)).OrderBy(a=>a.Id).ToArrayAsync() };
        await File.WriteAllTextAsync($"{dir}/{mode}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json", JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented=true }));
        Console.WriteLine(JsonSerializer.Serialize(new { Mode=mode, ChangedCatalogIds=changed, RejectedStreetBatch=rejection, ProtectedDataUnchanged=true, Searches=searches }));
    }
}
