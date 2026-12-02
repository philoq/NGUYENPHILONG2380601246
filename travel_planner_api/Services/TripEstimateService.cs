using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

// A separate assumption channel: never publishes KG assertions or verified route/price labels.
public sealed class TripEstimateService(TravelPlannerDbContext db)
{
    private sealed class Profile
    {
        public string Version { get; set; } = "";
        public string Basis { get; set; } = "";
        public double DistanceFactorLower { get; set; }
        public double DistanceFactorUpper { get; set; }
        public double SpeedLowerKph { get; set; }
        public double SpeedUpperKph { get; set; }
        public double MotorbikeSpeedLowerKph { get; set; }
        public double MotorbikeSpeedUpperKph { get; set; }
        public int BufferMinutes { get; set; }
        public double MaxStraightKm { get; set; }
        public int TaxiCapacity { get; set; }
        public int MotorbikeCapacity { get; set; }
        public decimal[] TaxiStart { get; set; } = [];
        public decimal[] TaxiPerKm { get; set; } = [];
        public decimal[] MotorbikePerKm { get; set; } = [];
        public decimal[] MotorbikePerDay { get; set; } = [];
        public Dictionary<string, decimal[]> Prices { get; set; } = new();
        public Dictionary<string, string> PlaceCategories { get; set; } = new();
        public List<AiEstimateReference> References { get; set; } = new();
        public Dictionary<string, string[]> PriceEvidence { get; set; } = new();
        public List<PlacePrice> PlacePrices { get; set; } = new();
        public List<DistanceRule> DistanceRules { get; set; } = new();
    }
    private sealed class PlacePrice
    {
        public string Name { get; set; } = "";
        public decimal[] Range { get; set; } = [];
        public string ReferenceId { get; set; } = "";
        public string Assumption { get; set; } = "";
    }
    private sealed class DistanceRule
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public double FromLatitude { get; set; }
        public double FromLongitude { get; set; }
        public double ToLatitude { get; set; }
        public double ToLongitude { get; set; }
        public double MaxEndpointKm { get; set; }
        public double Lower { get; set; }
        public double Upper { get; set; }
        public string ReferenceId { get; set; } = "";
    }
    private static readonly Lazy<Profile> Settings = new(() =>
    {
        using var stream = typeof(TripEstimateService).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-estimate-profile.json")!;
            var profile = JsonSerializer.Deserialize<Profile>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            static bool Range(decimal[] value) => value.Length == 2 && value[0] >= 0 && value[1] >= value[0];
            if (string.IsNullOrWhiteSpace(profile.Version) || profile.DistanceFactorLower < 1 || profile.DistanceFactorUpper < profile.DistanceFactorLower ||
                profile.SpeedLowerKph <= 0 || profile.SpeedUpperKph < profile.SpeedLowerKph || profile.MotorbikeSpeedLowerKph <= 0 ||
                profile.MotorbikeSpeedUpperKph < profile.MotorbikeSpeedLowerKph || profile.BufferMinutes is < 0 or > 60 ||
                profile.TaxiCapacity < 1 || profile.MotorbikeCapacity < 1 || profile.MaxStraightKm <= 0 ||
                new[] {profile.TaxiStart,profile.TaxiPerKm,profile.MotorbikePerKm,profile.MotorbikePerDay}.Any(v => !Range(v)) ||
                new[] {"breakfast","lunch","dinner","cafe","attraction","outdoor","religious"}.Any(k => !profile.Prices.ContainsKey(k) || !Range(profile.Prices[k])) ||
                profile.PlaceCategories.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is not ("outdoor" or "religious" or "attraction")) ||
                profile.PlaceCategories.Keys.Select(PlaceNameSearch.Key).Distinct().Count() != profile.PlaceCategories.Count)
                throw new InvalidOperationException("Bộ tham số dự trù không hợp lệ; cần kiểm tra phiên bản và đơn vị.");
            if (profile.References.Select(r=>r.Id).Distinct().Count()!=profile.References.Count ||
                profile.References.Any(r=>!Uri.TryCreate(r.Url,UriKind.Absolute,out var url) || url.Scheme!="https" || r.ReviewAfterDays<1) ||
                profile.PriceEvidence.Values.SelectMany(ids=>ids).Any(id=>!profile.References.Any(r=>r.Id==id)) ||
                profile.PlacePrices.Any(r=>!Range(r.Range) || !profile.References.Any(s=>s.Id==r.ReferenceId && s.Use=="calibration")) ||
                profile.DistanceRules.Any(r=>r.Lower<1 || r.Upper<r.Lower || r.MaxEndpointKm is <=0 or >1 ||
                    !Coordinates(r.FromLatitude,r.FromLongitude) || !Coordinates(r.ToLatitude,r.ToLongitude) ||
                    !profile.References.Any(s=>s.Id==r.ReferenceId && s.Use=="calibration")))
                throw new InvalidOperationException("Nguồn hiệu chỉnh dự trù không hợp lệ hoặc thiếu liên kết.");
            return profile;
    });
    private sealed record Point(string Name, double? Lat, double? Lon, int? LocationId, AiItineraryDestination? Activity = null);
    private sealed record Conflict(AiEstimatedLeg Leg, AiItineraryDestination? From, AiItineraryDestination? To);
    private static int? Start(AiItineraryDestination d) => TimeOnly.TryParseExact(d.ExpectedArrivalTime, "HH:mm", out var t) ? t.Hour * 60 + t.Minute : null;
    private static int? End(AiItineraryDestination d) => Start(d) is int n && d.DurationMinutes is > 0 ? n + d.DurationMinutes : null;
    private static bool Coordinates(double? lat, double? lon) => lat.HasValue && lon.HasValue && double.IsFinite(lat.Value) &&
        double.IsFinite(lon.Value) && Math.Abs(lat.Value) <= 90 && Math.Abs(lon.Value) <= 180;
    public static double StraightKm(double lat1, double lon1, double lat2, double lon2)
    {
        var r = Math.PI / 180; var a = Math.Pow(Math.Sin((lat2-lat1)*r/2),2) + Math.Cos(lat1*r)*Math.Cos(lat2*r)*Math.Pow(Math.Sin((lon2-lon1)*r/2),2);
        return 6371 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }
    private static decimal Round(decimal value) => Math.Ceiling(value / 1000) * 1000;
    private static bool Fresh(AiEstimateReference reference,DateOnly date) => date>=reference.CheckedOn && date<=reference.CheckedOn.AddDays(reference.ReviewAfterDays);
    private static string[] Sources(Profile profile,string category) => profile.PriceEvidence.GetValueOrDefault(category,[])
        .Select(id=>profile.References.Single(r=>r.Id==id)).Where(r=>r.Use=="calibration").Select(r=>r.Url).Distinct().ToArray();
    public static AiEstimatedLeg EstimateLeg(string from, double? fromLat, double? fromLon, string to, double? toLat, double? toLon,
        string mode, int people, int window, int reserved = 0, string assumption = "", DateOnly? travelDate = null)
    {
        var p = Settings.Value;
        if (people is < 1 or > 100) throw new ArgumentException("Số khách dự trù phải từ 1 đến 100.");
        if (!Coordinates(fromLat, fromLon) || !Coordinates(toLat, toLon) || mode is not ("taxi" or "motorbike"))
            return new(from, to, "unknown", null, null, null, null, null, 0, window, reserved, null, "unknown", null,
                assumption + " Thiếu tọa độ hợp lệ hoặc phương tiện chưa có bộ tham số; chưa xác định thời gian/giá.");
        var km = StraightKm(fromLat!.Value, fromLon!.Value, toLat!.Value, toLon!.Value);
        if (km > p.MaxStraightKm)
            return new(from, to, "unknown", km, null, null, null, null, 0, window, reserved, null, "unknown", null,
                "Khoảng cách vượt phạm vi dự trù Đà Lạt; cần đối chiếu tọa độ và phương án riêng.");
        // Directional rule, tied to nearby representative coordinates; never expand a lake name to all shores/entrances.
        var rule=p.DistanceRules.SingleOrDefault(r=>PlaceNameSearch.Key(r.From)==PlaceNameSearch.Key(from) &&
            PlaceNameSearch.Key(r.To)==PlaceNameSearch.Key(to) && StraightKm(fromLat.Value,fromLon.Value,r.FromLatitude,r.FromLongitude)<=r.MaxEndpointKm &&
            StraightKm(toLat.Value,toLon.Value,r.ToLatitude,r.ToLongitude)<=r.MaxEndpointKm &&
            Fresh(p.References.Single(s=>s.Id==r.ReferenceId),travelDate ?? DateOnly.FromDateTime(DateTime.UtcNow)));
        var factorLower=rule?.Lower ?? p.DistanceFactorLower;var factorUpper=rule?.Upper ?? p.DistanceFactorUpper;
        var lowerKm = km * factorLower; var upperKm = km * factorUpper;
        var lowerSpeed = mode == "motorbike" ? p.MotorbikeSpeedLowerKph : p.SpeedLowerKph;
        var upperSpeed = mode == "motorbike" ? p.MotorbikeSpeedUpperKph : p.SpeedUpperKph;
        var lower = (int)Math.Ceiling(lowerKm / upperSpeed * 60); var upper = (int)Math.Ceiling(upperKm / lowerSpeed * 60);
        var buffer = km < .001 ? 0 : p.BufferMinutes;
        var vehicles = (int)Math.Ceiling((double)people / (mode == "taxi" ? p.TaxiCapacity : p.MotorbikeCapacity));
        var rate = mode == "taxi" ? p.TaxiPerKm : p.MotorbikePerKm;
        var amount = km < .001 ? new AiMoneyRange(0, 0) : new AiMoneyRange(
            Round(((mode == "taxi" ? p.TaxiStart[0] : 0) + (decimal)lowerKm * rate[0]) * vehicles),
            Round(((mode == "taxi" ? p.TaxiStart[1] : 0) + (decimal)upperKm * rate[1]) * vehicles));
        return new(from, to, "estimated", Math.Round(km, 3), Math.Round(lowerKm, 3), Math.Round(upperKm, 3),
            lower, upper, buffer, window, reserved, Math.Max(0, window - reserved - upper - buffer),
            upper + buffer <= window - reserved ? "fits_assumptions" : "insufficient", amount,
            $"Khoảng cách thẳng × {factorLower.ToString(CultureInfo.InvariantCulture)}–{factorUpper.ToString(CultureInfo.InvariantCulture)}; tốc độ giả định {lowerSpeed}–{upperSpeed} km/h. " +
            (rule==null?"":$"Hệ số chặng hiệu chỉnh từ mẫu tham khảo {rule.ReferenceId}, không phải tuyến đã xác minh. ")+
            $"Giả định {vehicles} {(mode == "taxi" ? $"xe, tối đa {p.TaxiCapacity} khách/xe; giá theo chặng" : $"xe máy, {p.MotorbikeCapacity} người/xe; chặng chỉ tính nhiên liệu, tiền thuê tính riêng theo ngày")}. " +
            $"Tham số mỗi xe: {(mode == "taxi" ? p.TaxiStart[0] : 0)}–{(mode == "taxi" ? p.TaxiStart[1] : 0)}đ/chặng + {rate[0]}–{rate[1]}đ/km. " +
            (mode=="taxi"?"Mô hình cộng phí theo chặng là dự trù của ứng dụng, không mô phỏng đồng hồ hãng; không áp dụng ưu đãi hoặc giảm giá sau ngưỡng km. ":"")+assumption);
    }
    public async Task Apply(AiItineraryRequest input, AiItineraryResponse plan, bool allowVerifiedPrices = false, bool saving = false,bool preserveFixedMeals=false)
    {
        TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation.ValidateInput(input);
        plan.Estimation = null;
        if (!CuratedDalatPlanner.Supports(input.Destination)) {
            await new NhaTrangEstimateService(db).Apply(input,plan);
            return;
        }
        if (saving && CuratedDalatPlanner.RequiresCheckout(input))
        {
            var finalDay = plan.Days.SingleOrDefault(d => d.DayNumber == input.NumberOfDays);
            var checkout = finalDay?.Destinations.Where(d => d.LocationName == "Trả phòng" && d.ActivityType == "logistics").ToArray() ?? [];
            var packing = finalDay?.Destinations.Where(d => d.LocationName.StartsWith("Thu xếp hành lý") && d.ActivityType == "logistics").ToArray() ?? [];
            if (checkout.Length != 1 || packing.Length != 1 || checkout[0].DurationMinutes is not >=30 || packing[0].DurationMinutes is not >=30 ||
                End(packing[0]) == null || Start(checkout[0]) == null || End(packing[0]) > Start(checkout[0]))
                throw new ArgumentException("Lịch còn thiếu hoặc sai khung thu xếp hành lý/trả phòng ngày cuối. Hãy tạo lại lịch; giờ trả phòng chưa biết vẫn cần khung đề xuất.");
        }
        var profile = Settings.Value;
        var estimate = new AiTripEstimate { ProfileVersion = profile.Version, BudgetScope = "excluding_accommodation", References=profile.References.ToList(), SchedulingPolicy="bounded-meals-recovery-compact-grid5-v3" };
        var travelDate=input.StartDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var day in plan.Days) day.Destinations.RemoveAll(d => d.EstimateSlot is "travel" or "spare" or "recovery");
        var mealOrigins=plan.Days.SelectMany(d=>d.Destinations).Where(MovableMeal).ToDictionary(d=>d,d=>Start(d)!.Value);
        var originalTimes = plan.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit").ToDictionary(d => d, d => d.ExpectedArrivalTime);
        plan.Warnings.RemoveAll(w => (w.StartsWith("Đã dời ") || w.StartsWith("Đã bỏ ")) && w.Contains("di chuyển dự trù"));
        plan.Warnings = plan.Warnings.Select(w => w == "Chưa đủ giá tham quan và lưu trú để kết luận chuyến đi nằm trong ngân sách."
            ? "Chưa đủ các khoản ngoài lưu trú để kết luận đủ ngân sách theo phạm vi đã chọn." : w).ToList();
        var ids = plan.Days.SelectMany(d => d.Destinations).Select(d => d.LocationId).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var kinds = await db.LocationCatalogEntries.AsNoTracking().Where(c => ids.Contains(c.LocationId) && c.IsActive && c.Status == "approved")
            .Select(c => new { c.LocationId, c.Kind }).ToArrayAsync();
        var removed = 0;
        plan.PlanningMethod = "Lịch trình theo khu vực · thời gian và chi phí dự trù";
        for (var pass = 0; pass <= 48; pass++)
        {
            estimate.Days.Clear();
            estimate.Missing.Clear(); // Rebuild diagnostics for the final schedule, not abandoned trial windows.
            var conflicts = BuildLegs(input, plan, estimate);
            var conflict = conflicts.FirstOrDefault(c => c.To?.ActivityType == "visit" || c.From?.ActivityType == "visit");
            if(!saving && input.Pace!="relaxed" && conflicts.Count==0 && pass<48 && CompactWaiting(input,plan,estimate))continue;
            if (conflict == null || pass == 48) { estimate.NeedsAdjustment = conflicts.Count > 0; break; }
            if (saving) throw new ArgumentException("Thời gian dự trù mới không còn phù hợp lịch. Hãy tạo lại lịch trước khi lưu.");
            if (!preserveFixedMeals && TryMoveMeal(plan,conflict,mealOrigins)) continue;
            if (TryRepackBlock(input, plan, estimate, conflict.To?.ActivityType == "visit" ? conflict.To : conflict.From!)) continue;
            if (conflict.To?.ActivityType == "visit" && TryShift(plan, conflict.To, conflict.Leg)) continue;
            var visit = conflict.To?.ActivityType == "visit" ? conflict.To : conflict.From!;
            var name = visit.LocationName;
            if (visit.KnowledgeCheck?.ReferenceVisitWindow != null)
                plan.UnscheduledSuggestions.Add(new(plan.Days.Single(d=>d.Destinations.Contains(visit)).DayNumber,
                    new AiItineraryDestination { LocationName=name, Address=visit.Address, SourceUrl=visit.SourceUrl, ActivityType="visit" },
                    "Không còn khung tham quan phù hợp khi tính cả di chuyển và giờ mở cửa tham khảo."));
            plan.SchedulerObservations.Add(new(visit.PlaceId??"",name,new(plan.Days.Single(d=>d.Destinations.Contains(visit)).DayNumber,
                "estimate","dropped_timing","Đầu trên thời gian di chuyển dự trù không vừa khung trống; giữ các mốc cố định.")));
            visit.LocationName = "Nghỉ / chọn hoạt động gần hơn"; visit.ActivityType = "rest";
            visit.EstimateSlot = "removed_visit";
            visit.PlaceId = null; visit.LocationId = null; visit.Latitude = null; visit.Longitude = null; visit.SupplementalProofs = null;
            visit.KnowledgeCheck = null; visit.CostEstimation = null; visit.SourceUrl = null; visit.SourceReviewedOn = null;
            visit.RouteChecked = null; visit.RouteEvidence = null; visit.OpeningHoursChecked = null; visit.AccessStatus = null;
            visit.Condition = null; visit.AlternativeSuggestion = null;
            visit.Notes = $"Đã bỏ {name} vì đầu trên thời gian di chuyển dự trù không vừa khoảng trống. Giữ nguyên các mốc cố định.";
            visit.ActivitySummary = visit.Notes;
            plan.Warnings.Add(visit.Notes); removed++;
        }
        estimate.RemovedVisits = removed;
        foreach (var visit in plan.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit" && originalTimes.TryGetValue(d, out var old) && old != d.ExpectedArrivalTime))
        {
            estimate.ShiftedVisits++;
            plan.SchedulerObservations.Add(new(visit.PlaceId??"",visit.LocationName,new(plan.Days.Single(d=>d.Destinations.Contains(visit)).DayNumber,
                "estimate","shifted_timing",$"Dời giờ dự kiến từ {originalTimes[visit]} sang {visit.ExpectedArrivalTime} để đủ di chuyển dự trù.")));
            var message = $"Đã dời {visit.LocationName} sang {visit.ExpectedArrivalTime} để đủ thời gian di chuyển dự trù; không đổi mốc cố định.";
            plan.Warnings.Add(message);
            visit.Notes += "\nGiờ dự kiến được điều chỉnh theo thời gian di chuyển dự trù; chưa xác minh giờ mở cửa tại mốc mới.";
        }
        NormalizeTravelSlots(plan, estimate);
        foreach (var day in plan.Days)
        {
            var target = estimate.Days.Single(d => d.DayNumber == day.DayNumber);
            foreach (var pair in day.Destinations.Select((activity, index) => (activity, index)))
            {
                var d = pair.activity; var key = $"{day.DayNumber}:{pair.index + 1}";
                var kindOfTime=d.EstimateSlot=="recovery"?"recovery":MovableMeal(d)?"bounded":d.ActivityType=="visit" && d.OpeningHoursChecked!=true || d.ActivityType=="rest" ? "flexible"
                    : d.EstimateSlot=="travel" ? "derived" : "fixed";
                estimate.TimePolicies.Add(new(key,d.LocationName,kindOfTime,kindOfTime switch {
                    "bounded"=>"Giờ ăn đề xuất; khi tạo lịch có thể dời muộn tối đa 30 phút, nếu không vướng mốc tiếp theo. Không tự dời khi lưu.",
                    "flexible"=>"Có thể sắp xếp lại hoặc giảm hoạt động để giữ mốc cố định và thời gian nghỉ.",
                    "derived"=>"Khung di chuyển được tính từ các mốc hoạt động, không phải giờ đặt dịch vụ.",
                    "recovery"=>"Giữ ít nhất 15 phút nghỉ sau chặng dài trước hoạt động tiếp theo; không thay bằng điểm tham quan.",
                    _=>"Giữ giờ đến/về, nhận/trả phòng hoặc hoạt động có ràng buộc giờ."}));
                string? category = d.ActivityType == "meal" ? d.LocationName.Contains("sáng") ? "breakfast" : d.LocationName.Contains("trưa") ? "lunch" : "dinner" : null;
                var matchingKinds = kinds.Where(k => k.LocationId == d.LocationId).Select(k => k.Kind).Distinct().Take(2).ToArray();
                var kind = matchingKinds.Length == 1 ? matchingKinds[0] : null;
                var visiting = d.ActivityType is null or "visit";
                if (visiting && allowVerifiedPrices && d.LocationId.HasValue && d.KnowledgeCheck is { Price: "valid", VerifiedBaseCost: { } verified } && d.CostEstimation == verified)
                {
                    target.Costs.Add(new(key, d.LocationName, "activity", "verified", "group", 1, new(verified, verified), new(verified, verified), "Khoản giá KG đủ điều kiện áp dụng cho nhóm/ngày đi; không bao gồm các dịch vụ ngoài phạm vi nguồn.", d.KnowledgeCheck.Sources));
                    continue;
                }
                if (visiting && kind is "cafe" or "attraction")
                    category = kind == "cafe" ? "cafe" : d.LocationName.StartsWith("Hồ ") || d.LocationName.StartsWith("Chợ ") ? "outdoor"
                        : d.LocationName.StartsWith("Chùa ") || d.LocationName.StartsWith("Thiền viện ") ? "religious" : "attraction";
                if (visiting && kind == "attraction")
                    category = profile.PlaceCategories.SingleOrDefault(p => PlaceNameSearch.Key(p.Key) == PlaceNameSearch.Key(d.LocationName)).Value ?? category;
                if (category != null)
                {
                    var range = profile.Prices[category];
                    var sources=Sources(profile,category);
                    var specific=visiting && d.LocationId.HasValue && kind=="attraction" &&
                        d.KnowledgeCheck?.ReferenceHints?.Any(h=>h.Kind=="identity")==true ? null :
                        visiting && d.LocationId.HasValue && kind=="attraction" ? profile.PlacePrices.SingleOrDefault(p=>
                            PlaceNameSearch.Key(p.Name)==PlaceNameSearch.Key(d.LocationName) &&
                            Fresh(profile.References.Single(r=>r.Id==p.ReferenceId),travelDate.AddDays(day.DayNumber-1))) : null;
                    if(specific!=null) { range=specific.Range; sources=[profile.References.Single(r=>r.Id==specific.ReferenceId).Url]; }
                    target.Costs.Add(new(key, d.LocationName, category, "estimated", "person", input.NumberOfPeople,
                        new(range[0], range[1]), new(range[0] * input.NumberOfPeople, range[1] * input.NumberOfPeople),
                        specific?.Assumption ?? (category is "outdoor" or "religious" ? "Dự trù chi tiêu tùy chọn tại loại địa điểm này, không khẳng định có vé/phí bắt buộc; đầu dưới 0 không có nghĩa đã xác minh miễn phí."
                            : "Khoảng dự trù theo khu vực/loại hoạt động; không phải giá của cơ sở, chưa gồm hoạt động mua thêm hoặc yêu cầu ăn uống đặc biệt."), sources,
                        Spending: category is "outdoor" or "religious" ? "optional" : "core"));
                }
                else if (visiting) estimate.Missing.Add($"Chưa đủ danh tính/loại địa điểm để dự trù: {d.LocationName}.");
            }
            if (input.Transport == "motorbike")
            {
                var vehicles = (int)Math.Ceiling(input.NumberOfPeople / (double)profile.MotorbikeCapacity);
                var rate = profile.MotorbikePerDay;
                target.Costs.Add(new($"rental:{day.DayNumber}", "Thuê xe máy", "transport_rental", "estimated", "vehicle_day", vehicles,
                    new(rate[0], rate[1]), new(rate[0]*vehicles, rate[1]*vehicles), $"Giả định thuê đủ mỗi ngày lịch, {profile.MotorbikeCapacity} người/xe; chưa gồm tiền cọc, gửi xe và các phí khác. Không trừ khuyến mãi/xăng tặng kèm; nhiên liệu dự trù riêng nên có thể cao hơn chi thực tế.", Sources(profile,"motorbike_rental")));
            }
        }
        estimate.Assumptions.Add("Ngân sách không bao gồm chi phí lưu trú. Nơi ở chỉ dùng để xếp lịch và ước lượng di chuyển.");
        estimate.Assumptions.Add("Sau chặng có đầu trên thời gian chạy xe từ 45 phút, chừa thêm 15 phút nghỉ/chuẩn bị trước tham quan hoặc ăn tối, tách khỏi đệm di chuyển 10 phút. Giờ ăn đề xuất có thể dời muộn tối đa 30 phút khi tạo lịch; giờ xe và nhận/trả phòng được giữ.");
        if(profile.References.Any(r=>r.Use=="calibration" && !Fresh(r,travelDate.AddDays(plan.Days.Count-1))))
            estimate.Missing.Add("Ngày đi nằm ngoài cửa sổ rà soát nguồn tham khảo 90 ngày; các khoảng dự trù chưa được hiệu chỉnh lại theo ngày đi.");
        estimate.Assumptions.Add("Hệ số khoảng cách được đối chiếu trên tập mẫu OSRM nhỏ, không có kiểm chứng độc lập; tốc độ và nhiên liệu vẫn là giả định, chưa hiệu chỉnh bằng hành trình thực đo. Nguồn giá không xác nhận tuyến hoặc giao thông.");
        if (estimate.Days.Any(d => d.Legs.Any(l => l.Status == "unknown"))) estimate.Missing.Add("Một số chặng thiếu tọa độ/phương tiện, chưa tính đủ thời gian và chi phí di chuyển.");
        estimate.Missing.AddRange(["Chưa tính đi đến/rời Đà Lạt từ địa phương khác, thuế/phí chưa rõ, gửi xe và dịch vụ mua thêm.",
            "Quán ăn chưa chọn vị trí cụ thể; chưa tính đường vòng hoặc chi phí chờ phát sinh."]);
        estimate.Assumptions.AddRange([profile.Basis, "Khoảng cách đại diện, không phải tuyến đường; không kiểm chứng quyền ô tô, cổng vào, giờ mở cửa hoặc giao thông trực tiếp.",
            "Thời gian di chuyển gồm khoảng chạy xe và 10 phút dự phòng mỗi chặng; được phân bổ trong khoảng trống hiện có, không cộng hai lần.",
            "Bữa ăn chưa định vị được giả định gần điểm trước; bữa tối gần nơi ở. Các giả định này cần điều chỉnh khi chọn quán cụ thể."]);
        var amounts = estimate.Days.SelectMany(d => d.Costs).Concat(estimate.TripCosts).Where(c => c.Spending != "optional").Select(c => c.Amount)
            .Concat(estimate.Days.SelectMany(d => d.Legs).Where(l => l.Cost != null).Select(l => l.Cost!)).ToArray();
        var optional = estimate.Days.SelectMany(d => d.Costs).Concat(estimate.TripCosts).Where(c => c.Spending == "optional").Select(c => c.Amount).ToArray();
        estimate.CoreTotal = new(amounts.Sum(c => c.Lower), amounts.Sum(c => c.Upper));
        estimate.OptionalTotal = new(optional.Sum(c => c.Lower), optional.Sum(c => c.Upper));
        estimate.Total = new(estimate.CoreTotal.Lower + estimate.OptionalTotal.Lower, estimate.CoreTotal.Upper + estimate.OptionalTotal.Upper);
        string Budget(AiMoneyRange value) => input.Budget is not decimal budget ? "incomplete" : value.Lower > budget ? "partial_over" : value.Upper > budget ? "partial_risk" : "partial_within";
        estimate.BudgetStatus = Budget(estimate.CoreTotal);
        estimate.WithOptionalBudgetStatus = Budget(estimate.Total);
        estimate.Missing = estimate.Missing.Distinct().ToList();
        estimate.ScheduleKey = ScheduleKey(plan);
        plan.Estimation = estimate;
        AiItineraryService.ValidateGeneratedData(new() { GeneratedData=plan });
        if (saving && estimate.NeedsAdjustment) throw new ArgumentException("Khung giờ cố định không đủ cho thời gian di chuyển dự trù. Cần điều chỉnh giờ đến/về hoặc nơi ở trước khi lưu.");
    }

    private static bool Flexible(AiItineraryDestination d) => d.ActivityType == "rest" || d.ActivityType == "logistics" &&
        (d.LocationName.StartsWith("Dự phòng di chuyển") || d.LocationName.StartsWith("Nghỉ / chuẩn bị"));
    private static bool MovableMeal(AiItineraryDestination d)=>d.ActivityType=="meal" && d.OpeningHoursChecked!=true &&
        d.LocationName is "Ăn sáng" or "Ăn trưa" or "Ăn tối" && Start(d).HasValue && d.DurationMinutes is >0;
    private static int Recovery(AiEstimatedLeg leg,AiItineraryDestination? next)=>leg.Status=="estimated" && leg.UpperMinutes>=45 &&
        (next?.ActivityType=="visit" || next?.LocationName=="Ăn tối" && next.ActivityType=="meal")?15:0;
    private static bool TryMoveMeal(AiItineraryResponse plan,Conflict conflict,Dictionary<AiItineraryDestination,int> origins)
    {
        var meal=conflict.To;
        if(meal==null || !origins.TryGetValue(meal,out var origin) || Start(meal) is not int start) return false;
        var extra=conflict.Leg.UpperMinutes is int drive ? drive+conflict.Leg.BufferMinutes+conflict.Leg.RecoveryMinutes+conflict.Leg.ReservedMinutes-conflict.Leg.WindowMinutes
            : conflict.From!=null && End(conflict.From) is int previousEnd ? previousEnd-start : 0;
        if(extra<=0) return false;
        var proposed=start+(int)Math.Ceiling(extra/5d)*5;var finish=proposed+meal.DurationMinutes!.Value;
        if(proposed>origin+30 || finish>=1440) return false;
        var day=plan.Days.Single(d=>d.Destinations.Contains(meal));
        var barrier=day.Destinations.Where(d=>d!=meal && !Flexible(d) && Start(d)>=start).Select(d=>Start(d)!.Value).DefaultIfEmpty(1440).Min();
        if(finish>barrier) return false;
        foreach(var rest in day.Destinations.Where(d=>d!=meal && Flexible(d) && Start(d)<finish && End(d)>proposed).ToArray())
        {
            if(Start(rest)<start) return false;
        }
        foreach(var rest in day.Destinations.Where(d=>d!=meal && Flexible(d) && Start(d)<finish && End(d)>proposed).ToArray())
        {
            if(End(rest)<=finish)day.Destinations.Remove(rest);
            else { rest.DurationMinutes=End(rest)!.Value-finish;rest.ExpectedArrivalTime=TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(finish)).ToString("HH:mm"); }
        }
        meal.ExpectedArrivalTime=TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(proposed)).ToString("HH:mm");
        meal.Notes=string.Join("\n",meal.Notes.Split('\n').Where(l=>!l.StartsWith("Điều chỉnh giờ ăn:")))+
            $"\nĐiều chỉnh giờ ăn: dời muộn trong giới hạn 30 phút để dành đủ di chuyển và nghỉ; giữ nguyên thời lượng bữa ăn.";
        meal.ActivitySummary=null;day.Destinations=day.Destinations.OrderBy(Start).ToList();
        return true;
    }
    private static void ResetMovedVisit(AiItineraryDestination visit)
    {
        visit.RouteChecked=false; visit.OpeningHoursChecked=false; visit.RouteEvidence=null;
        if (visit.KnowledgeCheck != null) visit.KnowledgeCheck=visit.KnowledgeCheck with { Hours="unknown", Route="unknown", TransferMinutes=null };
    }
    private static bool CompactWaiting(AiItineraryRequest input,AiItineraryResponse plan,AiTripEstimate estimate)
    {
        foreach(var day in plan.Days)
        foreach(var visit in day.Destinations.Where(d=>d.ActivityType=="visit" && d.OpeningHoursChecked!=true).OrderBy(Start).ToArray())
        {
            var leg=estimate.Days.Single(d=>d.DayNumber==day.DayNumber).Legs.FirstOrDefault(l=>l.ToPoint?.LocationId==visit.LocationId && l.To==visit.LocationName);
            if(leg is not {Status:"estimated",Timing:"fits_assumptions",SpareMinutes:>=30} || leg.WindowStart==null || leg.WindowEnd==null)continue;
            var begin=day.Destinations.Where(d=>d.ActivityType!="visit" && !Flexible(d) && End(d)<=Start(visit)).Select(d=>End(d)!.Value).DefaultIfEmpty(420).Max();
            var end=day.Destinations.Where(d=>d.ActivityType!="visit" && !Flexible(d) && Start(d)>=Start(visit)).Select(d=>Start(d)!.Value).DefaultIfEmpty(1140).Min();
            // Keep explicit rest and suggestions. Only scheduler preparation/transfer placeholders may be repacked proactively.
            if(day.Destinations.Any(d=>d.ActivityType=="rest" && d.EstimateSlot!="removed_visit" && Start(d)>=begin && Start(d)<end &&
                !d.LocationName.StartsWith("Nghỉ / chuẩn bị") && !d.LocationName.StartsWith("Dự phòng di chuyển") &&
                d.LocationName is not ("Nghỉ ngơi trước bữa sáng" or "Nghỉ ngơi trước bữa trưa" or "Nghỉ ngơi trước bữa tối")))continue;
            if(TryRepackBlock(input,plan,estimate,visit))return true;
        }
        return false;
    }
    private static bool TryRepackBlock(AiItineraryRequest input, AiItineraryResponse plan, AiTripEstimate current, AiItineraryDestination seed)
    {
        if (Start(seed) is not int at) return false;
        var day=plan.Days.Single(d=>d.Destinations.Contains(seed));
        var fixedSlots=day.Destinations.Where(d=>d.ActivityType!="visit" && !Flexible(d)).ToArray();
        var begin=fixedSlots.Where(d=>End(d)<=at).Select(d=>End(d)!.Value).DefaultIfEmpty(420).Max();
        var end=fixedSlots.Where(d=>Start(d)>=at).Select(d=>Start(d)!.Value).DefaultIfEmpty(1140).Min();
        var visits=day.Destinations.Where(d=>d.ActivityType=="visit" && Start(d)>=begin && Start(d)<end).OrderBy(Start).ToArray();
        if (visits.Length==0) return false;
        var incoming=current.Days.Single(d=>d.DayNumber==day.DayNumber).Legs.FirstOrDefault(l=>l.ToPoint?.LocationId==visits[0].LocationId && l.To==visits[0].LocationName);
        if (incoming?.Status!="estimated" || incoming.FromPoint is not {} previous) return false;
        var proposed=new Dictionary<AiItineraryDestination,int>(); var cursor=begin;
        foreach(var visit in visits)
        {
            if(visit.DurationMinutes is not int duration || visit.KnowledgeCheck?.ReferenceHints?.Any(h=>h.Kind=="identity")==true) return false;
            var leg=EstimateLeg(previous.Name,previous.Latitude,previous.Longitude,visit.LocationName,visit.Latitude,visit.Longitude,input.Transport,input.NumberOfPeople,1440,
                travelDate:input.StartDate?.AddDays(day.DayNumber-1));
            if(leg.Status!="estimated" || leg.UpperMinutes==null) return false;
            var earliest=(int)Math.Ceiling((cursor+leg.UpperMinutes.Value+leg.BufferMinutes+Recovery(leg,visit))/5d)*5;
            var start=visit.OpeningHoursChecked==true ? Start(visit)!.Value
                : Math.Max(earliest,visit.KnowledgeCheck?.ReferenceVisitWindow?.StartMinute??0);
            if(start<earliest || start+duration>end || !KgPlannerValidation.FitsReferenceHours(visit,start,duration)) return false;
            proposed[visit]=start; cursor=start+duration;
            previous=new(visit.LocationName,visit.LocationId,visit.Latitude,visit.Longitude);
        }
        if(proposed.All(p=>Start(p.Key)==p.Value)) return false;
        var original=day.Destinations.ToList(); var times=visits.ToDictionary(d=>d,d=>d.ExpectedArrivalTime);
        day.Destinations.RemoveAll(d=>Flexible(d) && Start(d)>=begin && End(d)<=end);
        foreach(var p in proposed) p.Key.ExpectedArrivalTime=TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(p.Value)).ToString("HH:mm");
        day.Destinations=day.Destinations.OrderBy(Start).ToList();
        var trial=new AiTripEstimate(); var conflicts=BuildLegs(input,plan,trial);
        var block=visits.ToHashSet();
        if(conflicts.Any(c=>c.From!=null && block.Contains(c.From) || c.To!=null && block.Contains(c.To)))
        {
            foreach(var p in times) p.Key.ExpectedArrivalTime=p.Value;
            day.Destinations=original; return false;
        }
        foreach(var p in times.Where(p=>p.Key.ExpectedArrivalTime!=p.Value)) ResetMovedVisit(p.Key);
        return true;
    }
    private static void NormalizeTravelSlots(AiItineraryResponse plan, AiTripEstimate estimate)
    {
        static string Clock(int n)=>TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(n)).ToString("HH:mm");
        static AiItineraryDestination Spare(int start,int end,string note="Khoảng nghỉ/chuẩn bị còn lại sau khi đã dành thời gian di chuyển dự trù.")=>new()
        { LocationName=note.StartsWith("Khoảng dự phòng")?"Dự phòng chưa xác định":"Thời gian tự do / chuẩn bị",ActivityType="rest",EstimateSlot="spare",ExpectedArrivalTime=Clock(start),DurationMinutes=end-start,
            Notes=note+(note.StartsWith("Khoảng dự phòng")?"":" Chưa xếp thêm hoạt động trong khoảng này; chi tiêu tự chọn chưa tính.") };
        foreach(var day in plan.Days)
        {
            var legs=estimate.Days.Single(d=>d.DayNumber==day.DayNumber).Legs;
            foreach(var leg in legs.Where(l=>l.Status=="estimated" && l.Timing=="fits_assumptions" && l.WindowStart!=null && l.WindowEnd!=null).ToArray())
            {
                var start=(int)TimeOnly.ParseExact(leg.WindowStart!,"HH:mm").ToTimeSpan().TotalMinutes;
                var end=(int)TimeOnly.ParseExact(leg.WindowEnd!,"HH:mm").ToTimeSpan().TotalMinutes;
                var minutes=leg.UpperMinutes!.Value+leg.BufferMinutes;
                if(leg.ReservedMinutes>0)
                {
                    var composite=day.Destinations.FirstOrDefault(d=>End(d)==end &&
                        (d.LocationName.StartsWith("Đến Đà Lạt") || d.LocationName=="Di chuyển ra điểm khởi hành" || d.LocationName.StartsWith("Thu xếp hành lý")));
                    if(composite!=null)
                    {
                        composite.Notes=string.Join("\n",composite.Notes.Split('\n').Where(l=>!l.StartsWith("Phân bổ dự trù:")))+
                            $"\nPhân bổ dự trù: chạy xe {leg.LowerMinutes}–{leg.UpperMinutes} phút + dự phòng {leg.BufferMinutes} phút; giữ riêng {leg.ReservedMinutes} phút chuẩn bị/thủ tục, còn {leg.SpareMinutes} phút chưa phân bổ.";
                        composite.ActivitySummary=null;
                    }
                    continue;
                }
                if(end<=start || minutes+leg.RecoveryMinutes>end-start) continue;
                // Round the allocated end upwards; do not round the underlying speed estimate or shorten fixed windows.
                var gridPadding=(5-(start+minutes)%5)%5;
                if(minutes+gridPadding+leg.RecoveryMinutes<=end-start)minutes+=gridPadding;
                else gridPadding=0;
                // Keep short transition slack inside travel; preserve the separately required recovery slot.
                var roundingSlack=end-start-minutes-leg.RecoveryMinutes;
                if(day.Destinations.Any(d=>!Flexible(d) && Start(d)<end && End(d)>start)) continue;
                if(roundingSlack is >0 and <15)
                {
                    minutes+=roundingSlack;
                }
                var totalPadding=gridPadding+(roundingSlack is >0 and <15?roundingSlack:0);
                legs[legs.IndexOf(leg)]=leg with { RoundingMinutes=totalPadding,SpareMinutes=end-start-minutes-leg.RecoveryMinutes };
                foreach(var old in day.Destinations.Where(d=>Flexible(d) && Start(d)<end && End(d)>start).ToArray())
                {
                    var oldStart=Start(old)!.Value; var oldEnd=End(old)!.Value; day.Destinations.Remove(old);
                    if(oldStart<start)day.Destinations.Add(Spare(oldStart,start));
                    if(oldEnd>end)day.Destinations.Add(Spare(end,oldEnd));
                }
                var label=$"Di chuyển dự trù: {leg.From} → {leg.To}";
                if(minutes>0) day.Destinations.Add(new(){LocationName=label[..Math.Min(200,label.Length)],ActivityType="transfer",EstimateSlot="travel",
                    ExpectedArrivalTime=Clock(start),DurationMinutes=minutes,
                    Notes=$"Chạy xe ước lượng {leg.LowerMinutes}–{leg.UpperMinutes} phút + dự phòng {leg.BufferMinutes} phút."+
                        (totalPadding>0?$" Gồm thêm {totalPadding} phút làm tròn/đệm chuyển tiếp.":"")+
                        " Khung đã dành theo đầu trên, không cộng chi phí hoặc thời gian lần hai. Người dùng tự chọn đường đi."});
                if(leg.RecoveryMinutes>0) day.Destinations.Add(new(){LocationName="Nghỉ sau chặng dài",ActivityType="rest",EstimateSlot="recovery",
                    ExpectedArrivalTime=Clock(start+minutes),DurationMinutes=leg.RecoveryMinutes,
                    Notes="Dành 15 phút xuống xe, nghỉ và chuẩn bị trước hoạt động tiếp theo; tách riêng khỏi thời gian chạy xe và đệm di chuyển."});
                if(start+minutes+leg.RecoveryMinutes<end)day.Destinations.Add(Spare(start+minutes+leg.RecoveryMinutes,end));
            }
            var ordered=day.Destinations.OrderBy(Start).ToArray();
            for(var i=0;i+1<ordered.Length;i++)
            {
                if(End(ordered[i]) is not int start || Start(ordered[i+1]) is not int end || end-start<5)continue;
                var unknown=legs.Any(l=>l.Status=="unknown" && l.WindowStart!=null && l.WindowEnd!=null &&
                    TimeOnly.Parse(l.WindowStart).ToTimeSpan().TotalMinutes<end && TimeOnly.Parse(l.WindowEnd).ToTimeSpan().TotalMinutes>start);
                day.Destinations.Add(Spare(start,end,unknown?"Khoảng dự phòng; chặng liên quan chưa xác định, chưa coi là thời gian rảnh.":"Khoảng nghỉ/chuẩn bị chưa phân bổ giữa hai hoạt động."));
            }
            day.Destinations=day.Destinations.OrderBy(Start).ToList();
        }
    }
    private static bool TryShift(AiItineraryResponse plan, AiItineraryDestination visit, AiEstimatedLeg leg)
    {
        if (visit.OpeningHoursChecked == true || leg.UpperMinutes == null || Start(visit) is not int start || visit.DurationMinutes is not int duration) return false;
        var extra = leg.UpperMinutes.Value + leg.BufferMinutes + leg.RecoveryMinutes - (leg.WindowMinutes - leg.ReservedMinutes);
        if (extra <= 0 || extra > 120) return false;
        var proposed = start + (int)Math.Ceiling(extra / 5d) * 5;
        var day = plan.Days.Single(d => d.Destinations.Contains(visit));
        var barrier = day.Destinations.Where(d => d != visit && !Flexible(d) && Start(d) >= start).Select(d => Start(d)!.Value).DefaultIfEmpty(1140).Min();
        if (proposed + duration > barrier || proposed + duration >= 1440 || !KgPlannerValidation.FitsReferenceHours(visit,proposed,duration)) return false;
        var restSlots = day.Destinations.Where(d => d != visit && Flexible(d) && Start(d) >= start && Start(d) < proposed + duration).ToArray();
        if (restSlots.Any(d => End(d) == null)) return false;
        foreach (var rest in restSlots)
        {
            var end = End(rest);
            if (end == null) return false;
            if (end <= proposed + duration) day.Destinations.Remove(rest);
            else { rest.ExpectedArrivalTime = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(proposed + duration)).ToString("HH:mm"); rest.DurationMinutes = end - proposed - duration; }
        }
        visit.ExpectedArrivalTime = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(proposed)).ToString("HH:mm");
        visit.RouteChecked = false; visit.OpeningHoursChecked = false; visit.RouteEvidence = null;
        if (visit.KnowledgeCheck != null) visit.KnowledgeCheck = visit.KnowledgeCheck with { Hours="unknown", Route="unknown", TransferMinutes=null };
        day.Destinations = day.Destinations.OrderBy(d => Start(d)).ToList();
        return true;
    }

    private static List<Conflict> BuildLegs(AiItineraryRequest input, AiItineraryResponse plan, AiTripEstimate estimate)
    {
        Point Anchor(string role) => plan.SelectedPlaces.FirstOrDefault(p => p.Role == role) is { } p
            ? new(p.Name, p.Latitude, p.Longitude, p.LocationId) : new(role == "accommodation" ? "Nơi ở chưa định vị" : role == "arrival" ? "Nơi đến chưa định vị" : "Nơi khởi hành chưa định vị", null, null, null);
        var hotel = Anchor("accommodation"); var conflicts = new List<Conflict>();
        foreach (var day in plan.Days)
        {
            var target = new AiEstimateDay { DayNumber = day.DayNumber }; estimate.Days.Add(target);
            var ordered = day.Destinations.OrderBy(d => Start(d) ?? 1440).ToArray();
            Point previous = hotel; int? cursor = ordered.Select(Start).Where(n => n.HasValue).Min();
            var mealAssumption = "";
            void Connect(Point to, int? begin, int? finish, int reserved = 0,AiItineraryDestination? following=null)
            {
                if (previous.LocationId.HasValue && previous.LocationId == to.LocationId) { previous = to; cursor = finish; return; }
                var window = begin.HasValue && finish.HasValue ? Math.Max(0, finish.Value-begin.Value) : 0;
                var leg = EstimateLeg(previous.Name, previous.Lat, previous.Lon, to.Name, to.Lat, to.Lon, input.Transport,
                    input.NumberOfPeople, window, reserved, mealAssumption,input.StartDate?.AddDays(day.DayNumber-1));
                if (!begin.HasValue || !finish.HasValue) leg = leg with { Status="unknown", Timing="unknown", Cost=null, SpareMinutes=null, Assumption="Thiếu giờ/thời lượng để phân bổ chặng; chưa cộng chi phí." };
                var recovery=Recovery(leg,to.Activity??following);
                if(recovery>0)leg=leg with { RecoveryMinutes=recovery,SpareMinutes=Math.Max(0,window-reserved-leg.UpperMinutes!.Value-leg.BufferMinutes-recovery),
                    Timing=leg.UpperMinutes!.Value+leg.BufferMinutes+reserved+recovery<=window?"fits_assumptions":"insufficient" };
                static string? Clock(int? minute) => minute is >= 0 and < 1440 ? TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute.Value)).ToString("HH:mm") : null;
                leg = leg with { WindowStart=Clock(begin), WindowEnd=Clock(finish),
                    FromPoint=new(previous.Name,previous.LocationId,Coordinates(previous.Lat,previous.Lon)?previous.Lat:null,Coordinates(previous.Lat,previous.Lon)?previous.Lon:null),
                    ToPoint=new(to.Name,to.LocationId,Coordinates(to.Lat,to.Lon)?to.Lat:null,Coordinates(to.Lat,to.Lon)?to.Lon:null) };
                target.Legs.Add(leg);
                if (leg.Timing == "insufficient") conflicts.Add(new(leg, previous.Activity, to.Activity??following));
                previous = to; cursor = finish; mealAssumption = "";
            }
            AiItineraryDestination? last = null;
            foreach (var d in ordered)
            {
                if (last != null && End(last) > Start(d)) { estimate.Missing.Add($"Ngày {day.DayNumber} có hoạt động chồng giờ."); conflicts.Add(new(new("", "", "unknown", null,null,null,null,null,0,0,0,null,"insufficient",null,"Chồng giờ"), last, d)); }
                last = d;
                if (d.LocationName.StartsWith("Đến Đà Lạt"))
                { previous = Anchor("arrival"); Connect(hotel, Start(d), End(d), 20); continue; }
                if (d.LocationName == "Di chuyển ra điểm khởi hành")
                { Connect(Anchor("departure"), Start(d), End(d), 30); continue; }
                if (d.LocationName == "Thu xếp hành lý")
                { Connect(hotel, cursor, Start(d)); cursor = End(d); continue; }
                if (d.LocationName.StartsWith("Thu xếp hành lý"))
                { Connect(hotel, Start(d), End(d), 30); continue; }
                if (d.LocationName is "Nhận phòng" or "Trả phòng")
                { Connect(hotel, cursor, Start(d)); cursor = End(d); continue; }
                if (d.ActivityType == "meal")
                {
                    if (d.LocationName == "Ăn tối") Connect(hotel, cursor, Start(d),following:d);
                    cursor = End(d); mealAssumption = "Bữa ăn giả định gần điểm xuất phát, chưa có vị trí quán; chưa tính đường vòng.";
                    continue;
                }
                if (d.ActivityType is null or "visit")
                {
                    var conflict = d.KnowledgeCheck?.ReferenceHints?.Any(h => h.Kind == "identity" && h.Status == "reference_only") == true;
                    if (conflict) estimate.Missing.Add($"Chưa dùng tọa độ {d.LocationName} cho chặng dự trù vì còn cảnh báo danh tính/chi nhánh.");
                    var point = new Point(d.LocationName, d.LocationId.HasValue && !conflict ? d.Latitude : null, d.LocationId.HasValue && !conflict ? d.Longitude : null, d.LocationId, d);
                    Connect(point, cursor, Start(d)); cursor = End(d);
                }
            }
        }
        return conflicts;
    }
    private static string Hash(DateOnly? date, IEnumerable<string> rows) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + string.Join("|", rows))));
    public static string ScheduleKey(AiItineraryResponse plan) => Hash(plan.PlanningInput?.StartDate,
        plan.Days.OrderBy(d => d.DayNumber).SelectMany(day => day.Destinations.Select((d,i) => $"{day.DayNumber}:{plan.PlanningInput?.StartDate?.AddDays(day.DayNumber-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)}:{i+1}:{d.LocationName}:{d.ExpectedArrivalTime}:{d.DurationMinutes}:{d.ActivityType ?? "visit"}")));
    public static AiPlanningContext? ReadSavedContext(Itinerary itinerary)
    {
        var context = PlannerPlaceBinding.ReadContext(itinerary.AiPlanningInputJson);
        if (context?.Estimation is not { } estimate) return context;
        var key = SavedScheduleKey(itinerary);
        if (key != estimate.ScheduleKey) estimate.ScheduleStatus = "outdated";
        return context;
    }
    internal static string SavedScheduleKey(Itinerary itinerary)=>Hash(itinerary.StartDate,itinerary.ItineraryDays.OrderBy(d=>d.DayNumber)
        .SelectMany(day=>day.ItineraryDestinations.OrderBy(d=>d.VisitOrder).Select(d=>$"{day.DayNumber}:{day.Date?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)}:{d.VisitOrder}:{d.Location?.Name}:{d.ExpectedArrivalTime?.ToString("HH:mm")}:{d.DurationMinutes}:{d.ActivityType??"visit"}")));
}
