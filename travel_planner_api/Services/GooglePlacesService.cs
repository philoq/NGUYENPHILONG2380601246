using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.Services;

public record GooglePlaceAttribution(string Provider, string? ProviderUri);
public record GooglePlaceChoice(string Id, string Name, string Address, string MapsUrl, IReadOnlyList<GooglePlaceAttribution> Attributions);

public sealed class GooglePlacesService(IHttpClientFactory clients, IConfiguration config)
{
    private readonly object budgetLock = new();
    private DateOnly budgetDay;
    private int dailyCalls;
    public bool Configured => !string.IsNullOrWhiteSpace(config["GoogleMaps:ApiKey"]);
    public int DailyLimit => int.TryParse(config["GoogleMaps:SearchDailyLimit"], out var limit) ? Math.Clamp(limit, 0, 500) : 100;
    public static bool ValidId(string? id) => id != null && Regex.IsMatch(id, @"^[A-Za-z0-9_-]{5,255}$");
    public static string MapsLink(string id) => "https://www.google.com/maps/search/?api=1&query=Google%20Maps&query_place_id=" + Uri.EscapeDataString(id);

    public async Task<List<GooglePlaceChoice>> Search(string query, bool dalatOnly, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length is < 3 or > 200)
            throw new ArgumentException("Nhập tên hoặc địa chỉ từ 3 đến 200 ký tự.");
        if (!Configured) throw new InvalidOperationException("Chưa cấu hình Google Places. Đặt GoogleMaps__ApiKey trên máy chạy API và bật Places API (New) trong Google Cloud.");
        lock (budgetLock)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (budgetDay != today) { budgetDay = today; dailyCalls = 0; }
            if (dailyCalls >= DailyLimit) throw new InvalidOperationException("Đã đạt giới hạn tìm kiếm Google trong ngày của máy chủ. Vui lòng thử lại sau.");
            dailyCalls++;
        }
        var payload = new Dictionary<string, object> { ["textQuery"] = query.Trim(), ["languageCode"] = "vi", ["regionCode"] = "VN", ["pageSize"] = 5 };
        if (dalatOnly) payload["locationBias"] = new { rectangle = new { low = new { latitude = 11.75, longitude = 108.25 }, high = new { latitude = 12.1, longitude = 108.65 } } };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://places.googleapis.com/v1/places:searchText");
        request.Headers.Add("X-Goog-Api-Key", config["GoogleMaps:ApiKey"]);
        // Pro fields only: no photos, rating, opening hours, reviews, or wildcard.
        request.Headers.Add("X-Goog-FieldMask", "places.id,places.displayName,places.formattedAddress,places.location,places.attributions");
        request.Content = JsonContent.Create(payload);
        using var client = clients.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(12);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(response.StatusCode switch
                {
                    HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "Google Places từ chối truy cập. Kiểm tra API key, quyền Places API (New) và billing.",
                    HttpStatusCode.TooManyRequests => "Google Places đã hết hạn mức hoặc đang giới hạn lượt gọi.",
                    _ => "Google Places tạm thời không trả được kết quả. Vui lòng thử lại."
                });
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var results = new List<GooglePlaceChoice>();
            if (!json.RootElement.TryGetProperty("places", out var places)) return results;
            foreach (var place in places.EnumerateArray().Take(5))
            {
                var id = place.GetProperty("id").GetString();
                if (!ValidId(id)) continue;
                if (dalatOnly && (!place.TryGetProperty("location", out var location) ||
                    RouteEvidence.Number(location, "latitude") is not (>= 11.75 and <= 12.1) ||
                    RouteEvidence.Number(location, "longitude") is not (>= 108.25 and <= 108.65))) continue;
                var name = place.TryGetProperty("displayName", out var display) && display.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "";
                var address = place.TryGetProperty("formattedAddress", out var a) ? a.GetString() ?? "" : "";
                var attributions = new List<GooglePlaceAttribution>();
                if (place.TryGetProperty("attributions", out var attrs))
                    foreach (var attr in attrs.EnumerateArray())
                        attributions.Add(new(attr.TryGetProperty("provider", out var p) ? p.GetString() ?? "" : "",
                            attr.TryGetProperty("providerUri", out var uri) && Uri.TryCreate(uri.GetString(), UriKind.Absolute, out var safe) && safe.Scheme == "https" ? safe.AbsoluteUri : null));
                results.Add(new(id!, name, address, MapsLink(id!), attributions));
            }
            return results.DistinctBy(p => p.Id).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new TimeoutException("Google Places phản hồi quá lâu. Vui lòng thử lại."); }
        catch (JsonException) { throw new HttpRequestException("Google Places trả dữ liệu không hợp lệ."); }
        catch (KeyNotFoundException) { throw new HttpRequestException("Google Places trả dữ liệu thiếu trường bắt buộc."); }
        catch (InvalidOperationException) { throw new HttpRequestException("Google Places trả dữ liệu sai cấu trúc."); }
    }
}
