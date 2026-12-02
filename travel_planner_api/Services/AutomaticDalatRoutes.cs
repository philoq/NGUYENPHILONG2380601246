using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

public sealed class DalatRouteContext
{
    public Dictionary<string, MapPlace> Points { get; } = new();
    public Dictionary<string, MapCatalogPoint> Catalog { get; } = new();
    public Dictionary<(string From, string To), RouteEvidence> Routes { get; } = new();
    public string FallbackReason { get; set; } = "Chưa xác định đủ hai điểm để tính tuyến.";
    public RouteEvidence Evidence(string? from, string to) => from != null && Routes.TryGetValue((from, to), out var route)
        ? route : RouteEvidence.Fallback(FallbackReason);
    public Dictionary<(string From, string To), int> Minutes { get; } = new();
    public Dictionary<string, List<(int Start, int End)>> Hours { get; } = new();
    public List<string> Warnings { get; } = new();
    public int ArrivalBuffer => Minutes.TryGetValue(("arrival", "hotel"), out var m) ? Math.Max(60, m + 30) : 60;
    public int DepartureBuffer => Minutes.TryGetValue(("hotel", "departure"), out var m) ? Math.Max(90, m + 30) : 90;
    public int Travel(string? from, string? to, int fallback) => from != null && to != null && Minutes.TryGetValue((from, to), out var m) ? m : fallback;
    public int StartWithinHours(string id, int proposed, int duration)
    {
        proposed = (proposed + 4) / 5 * 5;
        if (!Hours.TryGetValue(id, out var windows)) return proposed;
        foreach (var window in windows)
        {
            var start = (Math.Max(proposed, window.Start) + 4) / 5 * 5;
            if (start + duration <= window.End) return start;
        }
        return 10000;
    }
    public static List<(int Start, int End)>? DailyHours(string? expression)
    {
        if (expression == "24/7") return new() { (0, 1440) };
        if (expression == null) return null;
        expression = expression.Replace("Mo-Su ", "").Trim();
        if (!Regex.IsMatch(expression, @"^\d{2}:\d{2}-\d{2}:\d{2}(,\s*\d{2}:\d{2}-\d{2}:\d{2})*$")) return null;
        var result = new List<(int Start, int End)>();
        foreach (var part in expression.Split(','))
        {
            var times = part.Trim().Split('-');
            if (!TimeOnly.TryParseExact(times[0], "HH:mm", out var start) || !TimeOnly.TryParseExact(times[1], "HH:mm", out var end) || end <= start) return null;
            result.Add(((int)start.ToTimeSpan().TotalMinutes, (int)end.ToTimeSpan().TotalMinutes));
        }
        return result.OrderBy(w => w.Start).ToList();
    }
}

public sealed class AutomaticDalatRoutes(TravelMapService maps, IConfiguration config)
{
    private static readonly Lazy<List<MapCatalogPoint>> Seeds = new(() =>
    {
        using var stream = typeof(AutomaticDalatRoutes).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-map-points.json")!;
        return JsonSerializer.Deserialize<List<MapCatalogPoint>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    });
    private static string Normalize(string s) => new(s.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());

    public static MapPlace? MatchPlace(string query, IEnumerable<MapPlace> candidates)
    {
        var matches = candidates.Where(p => p.Latitude is >= 11.75 and <= 12.1 && p.Longitude is >= 108.25 and <= 108.65)
            .Where(p => PlaceSearchPolicy.Matches(query, p, exactName: true))
            .DistinctBy(p => (p.OsmType, p.OsmId)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    public async Task<DalatRouteContext?> Prepare(AiItineraryRequest request)
    {
        if (config["TravelMaps:AutomaticEnabled"] == "false") return null;
        var context = new DalatRouteContext();
        foreach (var p in Seeds.Value)
        {
            context.Catalog[p.Id] = p;
            context.Points[p.Id] = p.RoutingPoint;
        }
        if (request.Transport != "taxi")
        {
            context.FallbackReason = "Chưa có bộ định tuyến phù hợp phương tiện đã chọn.";
            context.Warnings.Add("Chưa có bộ định tuyến xe máy: giữ dự phòng di chuyển theo khu vực, không dùng thời gian ô tô thay cho xe máy.");
            return context;
        }
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var searchProvider = config["TravelMaps:SearchProvider"] ?? "Local";
        var googleSearch = string.Equals(searchProvider, "Google", StringComparison.OrdinalIgnoreCase);
        foreach (var (key, label, query) in new[] { ("hotel", "nơi lưu trú", request.Accommodation), ("arrival", "điểm đến", request.ArrivalPlace), ("departure", "điểm khởi hành", request.DeparturePlace) })
        {
            if (string.IsNullOrWhiteSpace(query)) continue;
            if (string.Equals(searchProvider, "Local", StringComparison.OrdinalIgnoreCase))
            {
                context.Warnings.Add($"Chặng liên quan đến {label} đang dùng dự phòng. Danh mục nội bộ hiện hỗ trợ tra cứu; chưa nối vị trí đã chọn vào bộ tính tuyến tự động.");
                continue;
            }
            if (googleSearch)
            {
                var googleId = key switch { "hotel" => request.AccommodationGooglePlaceId, "arrival" => request.ArrivalGooglePlaceId, _ => request.DepartureGooglePlaceId };
                context.Warnings.Add(GooglePlacesService.ValidId(googleId)
                    ? $"Bạn đã chọn {label} trên Google Maps. Chặng liên quan vẫn dùng dự phòng; chưa tích hợp tính tuyến cho điểm Google."
                    : $"Chưa chọn {label} từ kết quả Google Places. Có thể dùng nút Tìm địa điểm trước khi tạo lịch; chặng này đang dùng dự phòng.");
                continue;
            }
            var expected = Normalize(query.Split(',')[0]);
            if (expected is "khachsan" or "homestay" or "benxe" or "sanbay" ||
                ((expected.Contains("phuongtrang") || expected.StartsWith("nhaxe")) && !Regex.IsMatch(query, @"\d")))
            {
                context.Warnings.Add($"Tên {label} chưa xác định một cơ sở cụ thể; lịch giữ dự phòng cho chặng này. Có thể bổ sung địa chỉ bến/văn phòng hoặc tên nơi ở.");
                continue;
            }
            try
            {
                using var lookupBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                lookupBudget.CancelAfter(TimeSpan.FromSeconds(4));
                var candidates = await maps.Search(query, lookupBudget.Token, dalatOnly: true);
                var match = MatchPlace(query, candidates);
                // A company name does not identify its boarding office, even if one match is returned.
                if (match != null) context.Points[key] = match;
                else context.Warnings.Add($"Nguồn bản đồ chưa trả về một vị trí khớp rõ ràng cho {label}: {query}. Giữ địa chỉ đã nhập và dùng dự phòng; không thay bằng đường/hẻm hoặc cơ sở gần giống.");
            }
            catch (Exception e) when (CanFallback(e))
            { context.Warnings.Add($"Chưa tra được {label}; giữ lịch với dự phòng di chuyển."); }
        }
        try
        {
            var keys = context.Points.Keys.Where(k => !context.Catalog.TryGetValue(k, out var p) || p.CanRoute).ToList();
            var matrix = await maps.DetailedMatrix(keys.Select(k => context.Points[k]).ToList(), budget.Token);
            for (var i = 0; i < keys.Count; i++)
            for (var j = 0; j < keys.Count; j++)
            {
                context.Routes[(keys[i], keys[j])] = matrix[i, j];
                if (matrix[i, j].RecommendedMinutes is int minutes) context.Minutes[(keys[i], keys[j])] = minutes;
            }
            foreach (var p in context.Catalog.Values.Where(p => !p.CanRoute))
            foreach (var key in context.Points.Keys)
            {
                var missing = RouteEvidence.Fallback("Địa điểm mới có tọa độ tâm khu vực; chưa xác định điểm tiếp cận.");
                context.Routes[(key, p.Id)] = missing;
                context.Routes[(p.Id, key)] = missing;
            }
        }
        catch (Exception e) when (CanFallback(e))
        {
            context.FallbackReason = "Dịch vụ tuyến đường chưa trả đủ dữ liệu hoặc đã hết thời gian chờ.";
            context.Warnings.Add("Dịch vụ tuyến đường chưa trả đủ dữ liệu; lịch sử dụng dự phòng 30/60 phút ở những chặng chưa kiểm tra được.");
        }
        // This catalog entry had opening_hours in OSM on 2026-10-18. Refresh before applying;
        // never impose stale seeded hours or infer opening times for the other entries.
        try
        {
            var temple = context.Points["truc-lam"];
            var source = await maps.Hours(temple.OsmType, temple.OsmId, budget.Token);
            var hours = DalatRouteContext.DailyHours(source.OpeningHours);
            if (hours != null) context.Hours["truc-lam"] = hours;
        }
        catch (Exception e) when (CanFallback(e)) { }
        context.Warnings.Add("Tuyến ô tô dùng OSRM và vị trí OpenStreetMap đối chiếu 18/10/2026; cộng 25% và 10 phút dự phòng, chưa có giao thông trực tiếp. Điểm cách đường quá 200 m dùng dự phòng; vị trí bản đồ chưa xác nhận cổng vào thực tế.");
        return context;
    }
    private static bool CanFallback(Exception e) => e is HttpRequestException or TimeoutException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException;
}
