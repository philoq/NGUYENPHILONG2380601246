using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

// Explicit local maintenance command; never exposed as an HTTP authentication path.
public static class CatalogMaintenance
{
    public static async Task Run(IServiceProvider services, int editorId, string command)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
        if (editorId <= 0 || !await db.Users.AnyAsync(u => u.UserId == editorId)) throw new InvalidOperationException("Tài khoản biên tập không tồn tại.");
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, editorId.ToString()) }, "LocalCatalogMaintenance")) };
        try
        {
            scope.ServiceProvider.GetRequiredService<CatalogAccess>().RequireEditor();
            var catalog = scope.ServiceProvider.GetRequiredService<LocationCatalogService>();
            if (command == "--catalog-danang-review")
            {
                await ReviewDanangMuseums(db, catalog);
                return;
            }
            if (command == "--catalog-danang-gate")
            {
                await ReviewDanangGate(db, catalog);
                return;
            }

            CatalogImportRequest seed;
            if (command == "--catalog-danang-pending")
                seed = new(DanangCatalogReview.Drafts().ToList());
            else
            {
                using var stream = typeof(CatalogMaintenance).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-catalog-seed.json")!;
                seed = await JsonSerializer.DeserializeAsync<CatalogImportRequest>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidOperationException("Thiếu dữ liệu danh mục.");
            }
            var result = await catalog.Import(seed with { Commit = true }, default);
            Console.WriteLine(JsonSerializer.Serialize(result));
        }
        finally { accessor.HttpContext = null; }
    }

    private static async Task ReviewDanangGate(TravelPlannerDbContext db, LocationCatalogService catalog)
    {
        const int catalogId = 42;
        const double latitude = 16.0745819;
        const double longitude = 108.2237879;
        const string sourceUrl = "https://www.openstreetmap.org/node/13290157394";
        var entry = await db.LocationCatalogEntries.AsNoTracking().Include(row => row.Location).Include(row => row.Aliases)
            .SingleAsync(row => row.Id == catalogId);
        if (entry.SeedKey != "danang-museum-main" || entry.VerificationScope != "name_address" ||
            DanangCatalogReview.ForEntry(entry)?.EntranceAddress != "31 Trần Phú, phường Hải Châu, Đà Nẵng")
            throw new InvalidOperationException("Hồ sơ không khớp cổng 31 Trần Phú đã đối chiếu.");

        var draft = LocationCatalogService.Draft(entry);
        var revision = entry.Revision;
        var matchesGate = draft.AccessLatitude == latitude && draft.AccessLongitude == longitude &&
            draft.AccessVehicle == "foot" && draft.AccessSourceUrl == sourceUrl;
        if (!matchesGate)
        {
            if (entry.Status != "approved" || draft.AccessLatitude.HasValue || draft.AccessLongitude.HasValue ||
                draft.AccessSourceUrl != null || draft.AccessReviewedOn.HasValue || draft.AccessVehicle != null)
                throw new InvalidOperationException("Hồ sơ chưa được duyệt hoặc đã có điểm tiếp cận khác.");

            draft.AccessLatitude = latitude;
            draft.AccessLongitude = longitude;
            draft.AccessSourceUrl = sourceUrl;
            draft.AccessReviewedOn = new DateOnly(2026, 11, 18);
            draft.AccessVehicle = "foot";
            var updated = await catalog.Update(catalogId, new(revision, draft), default);
            revision = JsonSerializer.SerializeToElement(updated).GetProperty("Revision").GetString()!;
        }
        if (!matchesGate || entry.Status == "pending")
        {
            const string note = "Đối chiếu cửa đón khách đi bộ 31 Trần Phú. OSM node 13290157394 v2, khảo sát ban đầu changeset 174403613, chỉnh hình học changeset 182503269. Đối chiếu ảnh mặt tiền Trần Phú https://vov.vn/van-hoa/da-nang-khanh-thanh-bao-tang-hien-dai-diem-nhan-van-hoa-ben-bo-song-han-post1187854.vov và thông báo cổng của bảo tàng https://www.baotangdanang.vn/thong-bao-don-khach-tham-quan-tai-bao-tang-da-nang. OSRM đi bộ đến lối nhánh từ Trần Phú, cách cửa 9,6 m. Điểm đón/trả taxi chưa xác minh.";
            await catalog.Review(catalogId, new(revision, "approve", note), default);
        }

        var approved = await catalog.List("approved", default);
        Console.WriteLine(JsonSerializer.SerializeToElement(approved).EnumerateArray()
            .Single(row => row.GetProperty("Id").GetInt32() == catalogId).GetRawText());
    }

    private static async Task ReviewDanangMuseums(TravelPlannerDbContext db, LocationCatalogService catalog)
    {
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(entry => entry.Location)
            .Where(entry => entry.Id == 41 || entry.Id == 42).OrderBy(entry => entry.Id).ToArrayAsync();
        if (entries.Length != 2 || entries[0].SeedKey != "danang-fine-arts-museum" ||
            entries[1].SeedKey != "danang-museum-main" ||
            entries.Any(entry => entry.VerificationScope != "name_address" || DanangCatalogReview.ForEntry(entry) == null))
            throw new InvalidOperationException("Hồ sơ #41 và #42 không khớp bằng chứng tên và địa chỉ đã đối chiếu.");

        foreach (var entry in entries.Where(entry => entry.Status == "pending"))
        {
            const string note = "Duyệt tên và địa chỉ công trình theo nguồn đơn vị vận hành. Giờ tham quan để tham khảo. Tọa độ cổng và điểm đón/trả taxi chưa xác minh.";
            await catalog.Review(entry.Id, new(entry.Revision, "approve", note), default);
        }

        var approved = await catalog.List("approved", default);
        var report = JsonSerializer.SerializeToElement(approved).EnumerateArray()
            .Where(entry => entry.GetProperty("Id").GetInt32() is 41 or 42);
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
