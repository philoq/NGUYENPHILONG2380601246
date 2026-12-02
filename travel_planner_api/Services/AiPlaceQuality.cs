using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

// Bounded local checks only. A model's URLs, IDs and coordinates never count as evidence.
public sealed class AiPlaceQuality(TravelPlannerDbContext db)
{
    private static readonly string[] Cities = ["Đà Lạt", "Đà Nẵng", "Nha Trang", "Hà Nội", "Hồ Chí Minh", "Huế", "Hội An", "Phan Thiết", "Vũng Tàu", "Cần Thơ", "Quy Nhơn"];
    private static readonly HashSet<string> Generic = new(["nhahangdiaphuong","nhahang","quanan","khachsan","baotang","diemthamquan","quancaphe","nhahangdalat","nhahangnhatrang","nhahangdanang"]);
    private static readonly HashSet<string> Logistics = new(["ansang","antrua","antoi","nghingoi","nghingoithoigiantudo","thoigiantudochuanbi","nhanphong","traphong"]);
    private static string Key(string? text) => LocationCatalogService.Key(text);
    internal static bool IsGenericName(string? name) => Generic.Contains(Key(name));
    public async Task Apply(string? destination, AiItineraryResponse plan)
    {
        var names = plan.Days.SelectMany(d => d.Destinations).Select(d => Key(d.LocationName)).Distinct().ToArray();
        // Name keys are already indexed in the catalog. No unbounded geocoder or web calls.
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location)
            .Where(e => e.IsActive && e.Status == "approved" && names.Contains(e.NormalizedName)).ToListAsync();
        var city = Key(destination);
        var counts = new Dictionary<string,int> { ["catalog_matched"] = 0, ["unverified"] = 0, ["conflict"] = 0 };
        foreach (var item in plan.Days.SelectMany(d => d.Destinations))
        {
            item.PlaceValidation = null;
            var name = Key(item.LocationName);
            var isLogistics = Logistics.Contains(name) || name.StartsWith("dichuyen") || name.StartsWith("duphongdichuyen") || name.StartsWith("nghingoi") || name.StartsWith("nghichuanbi") || name.StartsWith("chonhanphong") || name.StartsWith("thuxephanhly") || name.StartsWith("dendalat");
            if (isLogistics) continue;
            var reasons = new List<string>();
            var address = (item.Address ?? "").Trim();
            // Only explicit administrative components in an address can block saving.
            // A street named after another city, a shared place name or coordinates alone cannot.
            var addressParts = address.Split([',',';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(p => Key(p).Replace("thanhpho", "").Replace("tp", "")).ToArray();
            var otherCities = city.Length == 0 ? [] : Cities.Where(c => Key(c) != city && addressParts.Contains(Key(c))).ToArray();
            var requestedKnownCity = Cities.Any(c => Key(c) == city);
            var status = "unverified";
            int? catalogId = null; string? sourceUrl = null;
            if (requestedKnownCity && otherCities.Length > 0)
            {
                status = "conflict";
                reasons.Add($"Địa chỉ ghi {string.Join(", ",otherCities)}, khác điểm đến {destination}. Cần sửa hoặc bỏ địa điểm trước khi lưu.");
            }
            else
            {
                var matches = entries.Where(e => Key(e.Location.Name) == name && e.CityKey == city &&
                    e.VerificationScope == "name_address" && address.Length > 0 && Key(e.Location.Address) == Key(address)).ToArray();
                if (matches.Length == 1)
                {
                    status = "catalog_matched"; catalogId = matches[0].Id; sourceUrl = matches[0].SourceUrl;
                    reasons.Add("Tên và địa chỉ khớp một hồ sơ danh mục đang duyệt; chưa xác nhận giờ, giá hoặc hoạt động ngày đi.");
                }
                else
                {
                    if (Generic.Contains(name)) reasons.Add("Tên chung chung, chưa xác định cơ sở cụ thể.");
                    if (item.LocationName.Contains('_') || item.LocationName.Contains("http",StringComparison.OrdinalIgnoreCase)) reasons.Add("Tên có định dạng bất thường; cần đối chiếu địa điểm thực.");
                    if (entries.Any(e => Key(e.Location.Name) == name && e.CityKey != city)) reasons.Add("Tên trùng hồ sơ ở địa phương khác; chưa đủ căn cứ xác nhận cùng cơ sở.");
                    if (city.Length == 0) reasons.Add("Thiếu điểm đến đầu vào để kiểm tra tỉnh/thành.");
                    if (address.Length == 0) reasons.Add("Chưa có địa chỉ cụ thể để đối chiếu.");
                    if (reasons.Count == 0) reasons.Add("Chưa khớp duy nhất tên và địa chỉ trong danh mục đã duyệt; đây là gợi ý AI chưa xác minh.");
                }
            }
            item.PlaceValidation = new(status, reasons.ToArray(),catalogId,sourceUrl);
            counts[status]++;
        }
        plan.PlaceValidation = new(counts["catalog_matched"],counts["unverified"],counts["conflict"]);
    }
}
