using System.Text.Json;

namespace TravelPlannerAPI.Services;

public record RouteEvidence(string Status, string Reason, double? Kilometers = null,
    int? DrivingMinutes = null, int? BufferMinutes = null, int? RecommendedMinutes = null,
    double? FromSnapMeters = null, double? ToSnapMeters = null, string? DataVersion = null,
    DateTime? CheckedAtUtc = null, string Source = "OSRM ô tô")
{
    public static RouteEvidence Fallback(string reason) => new("fallback", reason);

    public static double? Number(JsonElement element, string key) => element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;

    public static RouteEvidence Evaluate(double? seconds, double? meters, double? fromSnap, double? toSnap,
        string? version, DateTime checkedAt, bool samePoint = false)
    {
        RouteEvidence Reject(string status, string reason) => new(status, reason, FromSnapMeters: fromSnap,
            ToSnapMeters: toSnap, DataVersion: version, CheckedAtUtc: checkedAt);
        if (seconds == null) return Reject("no_route", "Không tìm được tuyến giữa hai điểm.");
        if (!double.IsFinite(seconds.Value) || seconds < 0 || seconds >= 86400 || meters == null ||
            !double.IsFinite(meters.Value) || meters < 0 || fromSnap == null || toSnap == null || fromSnap < 0 || toSnap < 0)
            return Reject("fallback", "Dữ liệu tuyến thiếu hoặc không hợp lệ.");
        if (fromSnap > 200 || toSnap > 200)
            return Reject("fallback", "Điểm ghép vào đường cách vị trí gốc quá 200 m; cần kiểm tra lối vào.");
        if ((!samePoint && (seconds == 0 || meters == 0)) || (seconds > 0 && meters / seconds > 55.56))
            return Reject("fallback", "Khoảng cách hoặc tốc độ suy ra bất thường; cần kiểm tra tuyến.");
        var driving = (int)Math.Ceiling(seconds.Value / 60);
        var recommended = samePoint ? 0 : (int)Math.Ceiling(driving * 1.25) + 10;
        return new("routed", "Đã tính tuyến; chưa xác nhận lối vào hoặc giao thông thực tế.",
            Math.Round(meters.Value / 1000, 2), driving, recommended - driving, recommended,
            fromSnap, toSnap, version, checkedAt);
    }
}
