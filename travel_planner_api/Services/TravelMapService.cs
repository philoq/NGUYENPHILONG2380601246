using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace TravelPlannerAPI.Services;

public record MapPlace(string Name, string Address, double Latitude, double Longitude, string OsmType, long OsmId, string? HouseNumber = null, string? Street = null);
public record MapRouteRequest(double FromLatitude, double FromLongitude, double ToLatitude, double ToLongitude, int AvailableMinutes);
public record MapRouteResult(double? Kilometers, int? DrivingMinutes, int? RecommendedMinutes, bool Fits, DateTime CheckedAtUtc, RouteEvidence Evidence);
public record MapHours(string? OpeningHours, string SourceUrl, DateTime CheckedAtUtc, string Note);

// Small, user-triggered lookups only. Shared gate/cache bound provider traffic per API process.
public sealed class TravelMapService(IHttpClientFactory clients, IConfiguration config) : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 200 });
    private readonly SemaphoreSlim gate = new(1);
    private DateTime nextRequestUtc;

    private async Task<string> Fetch(string url, CancellationToken ct)
    {
        if (cache.TryGetValue(url, out string? cached)) return cached!;
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(url, out cached)) return cached!;
            var delay = nextRequestUtc - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            nextRequestUtc = DateTime.UtcNow.AddSeconds(1.1);
            using var client = clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TravelPlannerAcademicDemo/1.0");
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("Dịch vụ bản đồ tạm thời không trả dữ liệu. Hãy thử lại sau.");
            var body = await response.Content.ReadAsStringAsync(ct);
            cache.Set(url, body, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30) });
            return body;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new TimeoutException("Dịch vụ bản đồ phản hồi quá lâu. Lịch trình vẫn được giữ nguyên."); }
        finally { gate.Release(); }
    }

    public async Task<List<MapPlace>> Search(string query, CancellationToken ct, bool dalatOnly = false)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length is < 3 or > 200)
            throw new ArgumentException("Nhập tên và địa chỉ từ 3 đến 200 ký tự.");
        foreach (var variant in PlaceSearchPolicy.Queries(query, dalatOnly))
        {
            var candidates = await SearchCandidates(variant, ct, dalatOnly);
            var matches = candidates.Where(p => PlaceSearchPolicy.Matches(query, p))
                .DistinctBy(p => (p.OsmType, p.OsmId)).Take(5).ToList();
            if (matches.Count > 0) return matches;
        }
        return new();
    }

    private async Task<List<MapPlace>> SearchCandidates(string query, CancellationToken ct, bool dalatOnly)
    {
        var endpoint = (config["TravelMaps:PhotonUrl"] ?? "https://photon.komoot.io").TrimEnd('/');
        using var doc = JsonDocument.Parse(await Fetch($"{endpoint}/api/?q={Uri.EscapeDataString(query.Trim())}&limit=10" +
            (dalatOnly ? "&bbox=108.25,11.75,108.65,12.1" : ""), ct));
        var found = new List<MapPlace>();
        foreach (var item in doc.RootElement.GetProperty("features").EnumerateArray().Take(10))
        {
            var p = item.GetProperty("properties");
            string Read(string key) => p.TryGetProperty(key, out var value) ? value.ToString() : "";
            var coordinates = item.GetProperty("geometry").GetProperty("coordinates");
            if (dalatOnly && (coordinates[1].GetDouble() is < 11.75 or > 12.1 || coordinates[0].GetDouble() is < 108.25 or > 108.65)) continue;
            var type = Read("osm_type") switch { "N" => "node", "W" => "way", "R" => "relation", _ => "" };
            if (type == "" || !long.TryParse(Read("osm_id"), out var id)) continue;
            found.Add(new(Read("name"), string.Join(", ", new[] { Read("housenumber"), Read("street"), Read("district"), Read("city"), Read("state"), Read("country") }.Where(s => s.Length > 0)),
                coordinates[1].GetDouble(), coordinates[0].GetDouble(), type, id, Read("housenumber"), Read("street")));
        }
        return found;
    }

    public async Task<MapHours> Hours(string type, long id, CancellationToken ct)
    {
        if (type is not ("node" or "way" or "relation") || id <= 0) throw new ArgumentException("Mã địa điểm không hợp lệ.");
        using var doc = JsonDocument.Parse(await Fetch($"https://api.openstreetmap.org/api/0.6/{type}/{id}.json", ct));
        var element = doc.RootElement.GetProperty("elements")[0];
        string? hours = null;
        if (element.TryGetProperty("tags", out var tags) && tags.TryGetProperty("opening_hours", out var value)) hours = value.GetString();
        return new(hours, $"https://www.openstreetmap.org/{type}/{id}", DateTime.UtcNow,
            hours == null ? "Nguồn bản đồ chưa có giờ mở cửa. Cần xác nhận với địa điểm."
                : "Giờ do cộng đồng OpenStreetMap cung cấp, chưa xác nhận với đơn vị vận hành hoặc ngày đi. Chưa tự đánh giá mở/đóng cửa.");
    }

    public async Task<MapRouteResult> Route(MapRouteRequest r, CancellationToken ct)
    {
        if (!Valid(r.FromLatitude, r.FromLongitude) || !Valid(r.ToLatitude, r.ToLongitude) || r.AvailableMinutes is < 0 or > 1440)
            throw new ArgumentException("Tọa độ hoặc số phút dành cho di chuyển không hợp lệ.");
        string Point(double lat, double lon) => $"{lon.ToString(CultureInfo.InvariantCulture)},{lat.ToString(CultureInfo.InvariantCulture)}";
        var endpoint = (config["TravelMaps:OsrmUrl"] ?? "https://router.project-osrm.org").TrimEnd('/');
        using var doc = JsonDocument.Parse(await Fetch($"{endpoint}/route/v1/driving/{Point(r.FromLatitude, r.FromLongitude)};{Point(r.ToLatitude, r.ToLongitude)}?overview=false&radiuses=200;200", ct));
        var root = doc.RootElement;
        var now = DateTime.UtcNow;
        var version = Version(root);
        RouteEvidence evidence;
        if (root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() is "NoRoute" or "NoSegment")
            evidence = new("no_route", "Không tìm được tuyến ô tô giữa hai điểm.", DataVersion: version, CheckedAtUtc: now);
        else if (code.ValueKind != JsonValueKind.String || code.GetString() != "Ok" ||
            !root.TryGetProperty("routes", out var routes) || routes.ValueKind != JsonValueKind.Array || routes.GetArrayLength() == 0 ||
            !root.TryGetProperty("waypoints", out var waypoints) || waypoints.ValueKind != JsonValueKind.Array || waypoints.GetArrayLength() != 2)
            evidence = RouteEvidence.Fallback("Phản hồi tuyến thiếu hoặc không hợp lệ.") with { CheckedAtUtc = now, DataVersion = version };
        else
            evidence = RouteEvidence.Evaluate(RouteEvidence.Number(routes[0], "duration"), RouteEvidence.Number(routes[0], "distance"),
                RouteEvidence.Number(waypoints[0], "distance"), RouteEvidence.Number(waypoints[1], "distance"), version, now,
                r.FromLatitude == r.ToLatitude && r.FromLongitude == r.ToLongitude);
        return new(evidence.Kilometers, evidence.DrivingMinutes, evidence.RecommendedMinutes,
            evidence.Status == "routed" && evidence.RecommendedMinutes <= r.AvailableMinutes, now, evidence);
    }

    private static bool Valid(double lat, double lon) => double.IsFinite(lat) && double.IsFinite(lon) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    public async Task<int?[,]> Matrix(IReadOnlyList<MapPlace> points, CancellationToken ct)
    {
        var details = await DetailedMatrix(points, ct);
        var result = new int?[points.Count, points.Count];
        for (var i = 0; i < points.Count; i++)
        for (var j = 0; j < points.Count; j++) result[i, j] = details[i, j].RecommendedMinutes;
        return result;
    }

    private static string? Version(JsonElement root) => root.TryGetProperty("data_version", out var v) &&
        v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public async Task<RouteEvidence[,]> DetailedMatrix(IReadOnlyList<MapPlace> points, CancellationToken ct)
    {
        if (points.Count is < 2 or > 20 || points.Any(p => !Valid(p.Latitude, p.Longitude)))
            throw new ArgumentException("Danh sách điểm tính tuyến không hợp lệ.");
        var coordinates = string.Join(";", points.Select(p => FormattableString.Invariant($"{p.Longitude},{p.Latitude}")));
        var endpoint = (config["TravelMaps:OsrmUrl"] ?? "https://router.project-osrm.org").TrimEnd('/');
        using var doc = JsonDocument.Parse(await Fetch($"{endpoint}/table/v1/driving/{coordinates}?annotations=duration,distance&radiuses={string.Join(";", points.Select(_ => "200"))}", ct));
        var root = doc.RootElement;
        var result = new RouteEvidence[points.Count, points.Count];
        var now = DateTime.UtcNow;
        var version = Version(root);
        if (!root.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String || code.GetString() != "Ok")
        {
            var noRoute = code.ValueKind == JsonValueKind.String && code.GetString() is "NoRoute" or "NoSegment";
            for (var i = 0; i < points.Count; i++)
            for (var j = 0; j < points.Count; j++)
                result[i, j] = new(noRoute ? "no_route" : "fallback", noRoute ? "Không tìm được tuyến ô tô." : "Dịch vụ không trả được ma trận tuyến.", DataVersion: version, CheckedAtUtc: now);
            return result;
        }
        bool Array(string key, out JsonElement value) => root.TryGetProperty(key, out value) &&
            value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == points.Count;
        var shapeValid = Array("durations", out var durations) & Array("distances", out var distances) &
            Array("sources", out var sources) & Array("destinations", out var destinations);
        bool RowsValid(JsonElement table) => table.EnumerateArray().All(row => row.ValueKind == JsonValueKind.Array &&
            row.GetArrayLength() == points.Count && row.EnumerateArray().All(v => v.ValueKind is JsonValueKind.Number or JsonValueKind.Null));
        shapeValid = shapeValid && RowsValid(durations) && RowsValid(distances);
        double? Cell(JsonElement table, int i, int j) => table[i].ValueKind == JsonValueKind.Array &&
            table[i].GetArrayLength() == points.Count && table[i][j].ValueKind == JsonValueKind.Number &&
            table[i][j].TryGetDouble(out var n) ? n : null;
        for (var i = 0; i < points.Count; i++)
        for (var j = 0; j < points.Count; j++)
        {
            result[i, j] = !shapeValid ? RouteEvidence.Fallback("Ma trận tuyến thiếu hoặc sai kích thước.") with { CheckedAtUtc = now, DataVersion = version }
                : RouteEvidence.Evaluate(Cell(durations, i, j), Cell(distances, i, j), RouteEvidence.Number(sources[i], "distance"),
                    RouteEvidence.Number(destinations[j], "distance"), version, now, i == j);
        }
        return result;
    }
    public void Dispose() { cache.Dispose(); gate.Dispose(); }
}
