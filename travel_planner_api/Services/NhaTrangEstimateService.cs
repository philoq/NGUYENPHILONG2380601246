using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

// Assumptions for budgeting only; never publish these values as KG prices or verified routes.
public sealed class NhaTrangEstimateService(TravelPlannerDbContext db)
{
    private sealed class Profile
    {
        public string Version { get; set; } = "";
        public Dictionary<string, decimal[]> Prices { get; set; } = new();
        public decimal[] TaxiPerKm { get; set; } = [];
        public decimal[] TaxiMinimum { get; set; } = [];
        public decimal[] MotorbikePerDay { get; set; } = [];
        public decimal[] FuelPerKm { get; set; } = [];
        public double[] DistanceFactors { get; set; } = [];
        public double[] SpeedKph { get; set; } = [];
        public double MaxStraightKm { get; set; }
        public int TaxiCapacity { get; set; }
        public int MotorbikeCapacity { get; set; }
        public int BufferMinutes { get; set; }
        public string TaxiReference { get; set; } = "";
    }
    private static readonly Lazy<Profile> Settings = new(() => {
        using var stream = typeof(NhaTrangEstimateService).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.nha-trang-estimate-profile.json")!;
        var p = JsonSerializer.Deserialize<Profile>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        static bool Range(decimal[] r) => r.Length == 2 && r[0] >= 0 && r[1] >= r[0];
        if (string.IsNullOrWhiteSpace(p.Version) || new[] { "breakfast", "lunch", "dinner", "cafe", "attraction", "outdoor", "religious" }.Any(k => !p.Prices.TryGetValue(k, out var r) || !Range(r)) ||
            new[] { p.TaxiPerKm, p.TaxiMinimum, p.MotorbikePerDay, p.FuelPerKm }.Any(r => !Range(r)) ||
            p.DistanceFactors.Length != 2 || p.DistanceFactors[0] < 1 || p.DistanceFactors[1] < p.DistanceFactors[0] ||
            p.SpeedKph.Length != 2 || p.SpeedKph[0] <= 0 || p.SpeedKph[1] < p.SpeedKph[0] || p.MaxStraightKm <= 0 ||
            p.TaxiCapacity < 1 || p.MotorbikeCapacity < 1 || p.BufferMinutes < 0)
            throw new InvalidOperationException("Bộ tham số dự trù Nha Trang không hợp lệ.");
        return p;
    });

    public async Task Apply(AiItineraryRequest input, AiItineraryResponse plan)
    {
        if (LocationCatalogService.Key(input.Destination) != "nhatrang") return;
        ItineraryTimePolicy.ValidateWindow(input,plan);
        if (input.NumberOfPeople is < 1 or > 100) throw new ArgumentException("Số người dự trù phải từ 1 đến 100.");
        var p = Settings.Value;
        // Re-read canonical coordinates/kind at generation and save, not client/model coordinates.
        var ids = plan.Days.SelectMany(d => d.Destinations).Select(d => d.LocationId).Where(id => id.HasValue).ToArray();
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location)
            .Where(e => ids.Contains(e.LocationId) && e.CityKey == "nhatrang" && e.Status == "approved" && e.IsActive && e.VerificationScope == "name_address").ToArrayAsync();
        LocationCatalogEntry? Entry(AiItineraryDestination d) => entries.SingleOrDefault(e => e.LocationId == d.LocationId && e.Location.Name == d.LocationName && (e.Location.Address ?? "") == d.Address);
        var estimate = new AiTripEstimate { ProfileVersion = p.Version, BudgetScope = "excluding_accommodation", Method = "regional_assumption_ranges", SchedulingPolicy = "cost_only_no_rescheduling" };
        estimate.Assumptions.AddRange([
            "Mức ăn uống, cà phê, tham quan, thuê xe và nhiên liệu là giả định ngân sách do ứng dụng đặt cho Nha Trang; chưa phải khảo sát giá trung bình hoặc báo giá của cơ sở được chọn.",
            "Tính theo số người, không phân biệt người lớn/trẻ em hoặc miễn giảm. Không tự thêm bữa ăn hay thay đổi lịch để tăng dự trù.",
            "Taxi: lấy mức lớn hơn giữa mức tối thiểu 30.000–40.000đ/chặng và 15.500–20.000đ/km quy đổi, nhân số xe (4 người/xe). Đây là mô hình ứng dụng, không phải đồng hồ tính cước hãng.",
            "Khoảng cách thẳng × 1,2–1,6; tốc độ 15–30 km/h và 10 phút đệm là giả định, chưa hiệu chỉnh bằng hành trình thực tế; không xác minh tuyến, cổng vào hoặc quyền ô tô.",
            "Giữ nguyên giờ hoạt động. Dự trù chi phí không xác nhận lịch đủ thời gian di chuyển hoặc giờ mở cửa."
        ]);
        estimate.References.Add(new("nha-trang-taxi", "Green SM · thông tin taxi Nha Trang", p.TaxiReference, "Green SM", new(2026, 11, 24), "VND/km", 15500, 20000,
            "Mốc tham khảo cước taxi; không áp dụng như báo giá của chuyến đi.", "Bài ngày 12/02/2025, giá có thể thay đổi. Các mức tối thiểu/hệ số khác là giả định ứng dụng.", "reference_only"));
        foreach (var day in plan.Days)
        {
            day.TransportEstimate = null;
            day.TransportNote = null;
            var target = new AiEstimateDay { DayNumber = day.DayNumber };
            estimate.Days.Add(target);
            for (var i = 0; i < day.Destinations.Count; i++)
            {
                var d = day.Destinations[i];
                d.CostEstimation = null; // Never keep a scalar model guess alongside a new range.
                var entry = Entry(d);
                string? category = d.ActivityType == "meal" ? MealCategory(d.ExpectedArrivalTime) : entry?.Kind switch {
                    "cafe" => "cafe",
                    "attraction" => d.LocationName == "Nhà thờ Núi Nha Trang" ? "religious" : d.LocationName == "Tháp Trầm Hương" ? "outdoor" : "attraction",
                    _ => null
                };
                if (d.ActivityType is "rest" or "transfer" or "logistics") continue;
                if (category == null) { estimate.Missing.Add($"Ngày {day.DayNumber} · {d.LocationName}: chưa tính, chưa đủ loại hoạt động để chọn mức dự trù."); continue; }
                var r = p.Prices[category];
                target.Costs.Add(new($"{day.DayNumber}:{i + 1}", d.LocationName, category, "estimated", "person", input.NumberOfPeople,
                    new(r[0], r[1]), new(r[0] * input.NumberOfPeople, r[1] * input.NumberOfPeople),
                    category is "religious" or "outdoor" ? "Chi tiêu tùy chọn theo loại địa điểm; không khẳng định có vé bắt buộc hoặc đã xác minh miễn phí."
                        : "Mức dự trù theo loại hoạt động của ứng dụng; chưa phải giá vé/thực đơn của địa điểm này. Thuế và phụ thu chưa xác định.",
                    Spending: category is "religious" or "outdoor" ? "optional" : "core"));
            }
            for (var i = 1; i < day.Destinations.Count; i++)
            {
                var from = day.Destinations[i - 1]; var to = day.Destinations[i];
                var a = Entry(from); var b = Entry(to);
                var start = Minutes(to.ExpectedArrivalTime); var end = Minutes(from.ExpectedArrivalTime) is int n && from.DurationMinutes is int duration ? n + duration : (int?)null;
                var window = start.HasValue && end.HasValue ? start.Value - end.Value : 0;
                var leg = Leg(p, from.LocationName, a?.Location, to.LocationName, b?.Location, input.Transport, input.NumberOfPeople, window);
                target.Legs.Add(leg);
                if (leg.Status == "unknown") estimate.Missing.Add($"Ngày {day.DayNumber} · {from.LocationName} → {to.LocationName}: di chuyển chưa tính (thiếu tọa độ danh mục hoặc ngoài phạm vi/phương tiện hỗ trợ).");
            }
            if (input.Transport == "motorbike")
            {
                var vehicles = (int)Math.Ceiling(input.NumberOfPeople / (double)p.MotorbikeCapacity); var r = p.MotorbikePerDay;
                target.Costs.Add(new($"rental:{day.DayNumber}", "Thuê xe máy", "transport_rental", "estimated", "vehicle_day", vehicles,
                    new(r[0], r[1]), new(r[0] * vehicles, r[1] * vehicles), "Giả định thuê đủ mỗi ngày lịch, 2 người/xe; nhiên liệu của các chặng đủ tọa độ được tính riêng. Chưa tính tiền cọc/gửi xe."));
            }
        }
        estimate.Missing.AddRange(["Chưa tính lưu trú và vé đi đến/rời Nha Trang từ địa phương khác (ngoài phạm vi ngân sách).",
            "Chưa tính chặng từ nơi ở/bến xe/sân bay đến lịch tham quan và chặng trở về; chưa tính đường vòng tới quán ăn chưa định vị.",
            "Thuế/phụ thu chưa rõ, phí chờ, gửi xe/hành lý và hoạt động mua thêm: chưa tính."]);
        estimate.Missing = estimate.Missing.Distinct().ToList();
        var costs = estimate.Days.SelectMany(d => d.Costs).ToArray();
        var core = costs.Where(c => c.Spending != "optional").Select(c => c.Amount).Concat(estimate.Days.SelectMany(d => d.Legs).Where(l => l.Cost != null).Select(l => l.Cost!)).ToArray();
        var optional = costs.Where(c => c.Spending == "optional").Select(c => c.Amount).ToArray();
        estimate.CoreTotal = new(core.Sum(c => c.Lower), core.Sum(c => c.Upper));
        estimate.OptionalTotal = new(optional.Sum(c => c.Lower), optional.Sum(c => c.Upper));
        estimate.Total = new(estimate.CoreTotal.Lower + estimate.OptionalTotal.Lower, estimate.CoreTotal.Upper + estimate.OptionalTotal.Upper);
        string Budget(AiMoneyRange r) => input.Budget is not decimal budget ? "incomplete" : r.Lower > budget ? "partial_over" : r.Upper > budget ? "partial_risk" : "partial_within";
        estimate.BudgetStatus = Budget(estimate.CoreTotal); estimate.WithOptionalBudgetStatus = Budget(estimate.Total);
        estimate.ScheduleKey = TripEstimateService.ScheduleKey(plan);
        plan.Estimation = estimate; plan.EstimatedActivityTotal = null;
    }
    private static int? Minutes(string value) => TimeOnly.TryParseExact(value, "HH:mm", out var t) ? t.Hour * 60 + t.Minute : null;
    private static string? MealCategory(string value) => Minutes(value) is not int n ? null : n < 10 * 60 ? "breakfast" : n < 16 * 60 ? "lunch" : "dinner";
    private static bool Coordinates(Location? p) => p?.Latitude is double lat && p.Longitude is double lon && double.IsFinite(lat) && double.IsFinite(lon) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    private static AiEstimatedLeg Leg(Profile p, string from, Location? a, string to, Location? b, string mode, int people, int window)
    {
        AiEstimatedLeg Unknown() => new(from, to, "unknown", null, null, null, null, null, 0, window, 0, null, "unknown", null, "Chưa tính; chỉ dùng tọa độ từ danh mục đã duyệt, không lấy tọa độ AI hoặc bỏ qua điểm trung gian chưa định vị.");
        if (!Coordinates(a) || !Coordinates(b) || mode is not ("taxi" or "motorbike")) return Unknown();
        var km = TripEstimateService.StraightKm(a!.Latitude!.Value, a.Longitude!.Value, b!.Latitude!.Value, b.Longitude!.Value);
        if (km > p.MaxStraightKm) return Unknown();
        var lower = Math.Round(km * p.DistanceFactors[0], 2); var upper = Math.Round(km * p.DistanceFactors[1], 2);
        var min = (int)Math.Ceiling(lower / p.SpeedKph[1] * 60); var max = (int)Math.Ceiling(upper / p.SpeedKph[0] * 60);
        var vehicles = (int)Math.Ceiling(people / (double)(mode == "taxi" ? p.TaxiCapacity : p.MotorbikeCapacity));
        decimal Round(decimal v) => Math.Ceiling(v / 1000) * 1000;
        var cost = mode == "taxi" ? new AiMoneyRange(Round(Math.Max(p.TaxiMinimum[0], (decimal)lower * p.TaxiPerKm[0]) * vehicles), Round(Math.Max(p.TaxiMinimum[1], (decimal)upper * p.TaxiPerKm[1]) * vehicles))
            : new AiMoneyRange(Round((decimal)lower * p.FuelPerKm[0] * vehicles), Round((decimal)upper * p.FuelPerKm[1] * vehicles));
        return new(from, to, "estimated", km, lower, upper, min, max, p.BufferMinutes, window, 0, window - max - p.BufferMinutes,
            window >= max + p.BufferMinutes ? "fits" : "insufficient", cost,
            $"Giả định {vehicles} xe; {(mode == "taxi" ? "chi phí taxi" : "nhiên liệu, tiền thuê tính riêng")}. Tọa độ đại diện, không phải tuyến đã xác minh. Không tự dời giờ khi khung chưa đủ.");
    }
}
