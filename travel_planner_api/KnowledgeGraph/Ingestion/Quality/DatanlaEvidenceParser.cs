using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record DatanlaObservation(string Field, string Scope, string Value, string Url, string Locator);
public sealed record DatanlaFinding(string Field, string Scope, string Status, string[] Missing, DatanlaObservation[] Observations);
public sealed record DatanlaSourceCheck(string Url, string Status);
public sealed record DatanlaEvidenceReport(int CatalogId, Guid EntityId, DatanlaSourceCheck[] Sources, DatanlaFinding[] Findings);

public static class DatanlaEvidenceParser
{
    public const string Destinations = "https://dalattourist.com.vn/diem-den/";
    public const string Tickets = "https://dalattourist.com.vn/dat-ve/buoc1";
    public const string Activities = "https://dalattourist.com.vn/hoat-dong";
    internal static IReadOnlyList<string> Urls { get; } = Array.AsReadOnly(new[] { Destinations, Tickets, Activities });
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);
    private static Match Match(string input, string pattern) =>
        Regex.Match(input, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
    private static IEnumerable<JsonElement> Items(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray() : Enumerable.Empty<JsonElement>();
    private static string? Text(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;
    private static int? Number(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property) &&
        int.TryParse(property.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    public static DatanlaObservation[] Parse(string url, string html)
    {
        if (!Urls.Contains(url)) throw new ArgumentException("Nguồn ngoài phạm vi Datanla.");
        var data = Match(html, @"\bdata-page=""([^""]+)""");
        if (!data.Success) return [];
        using var document = JsonDocument.Parse(WebUtility.HtmlDecode(data.Groups[1].Value));
        if (!document.RootElement.TryGetProperty("props", out var props)) return [];
        var locations = Items(props, "locations").Where(r => Text(r, "slug") == "khu-du-lich-datanla" && Number(r, "active") == 1).ToArray();
        if (locations.Length != 1 || Number(locations[0], "id") is not int locationId) return [];
        var result = new List<DatanlaObservation>();

        var slugs = url == Destinations ? new[] { "khu-du-lich-datanla" } : url == Tickets
            ? new[] { "ve-tham-quan-thac-datanla", "xe-truot-thac-1-mot-chieu", "xe-truot-thac-1-khu-hoi", "xe-truot-thac-3-khu-hoi", "zipline-1500m" }
            : new[] { "xe-truot-thac-1", "xe-truot-thac-3", "zipline-1500m" };
        var collection = url == Tickets ? "products" : "blogs";
        foreach (var slug in slugs)
        {
            var rows = Items(props, collection).Where(r => Text(r, "slug") == slug && Number(r, "active") == 1 &&
                (url == Destinations || Number(r, "location_id") == locationId)).ToArray();
            if (rows.Length != 1) continue;
            var row = rows[0];
            var translations = Items(row, "translations").Where(t => Number(t, "language_id") == 1).ToArray();
            if (translations.Length != 1) continue;
            var translation = translations[0];
            var locator = $"{collection}[slug={slug}].translations[language_id=1]";
            var lines = new[] { Text(translation, "description"), Text(translation, "content") }
                .OfType<string>().SelectMany(Lines).Distinct().ToArray();
            var scope = slug switch
            {
                "khu-du-lich-datanla" => "site",
                "ve-tham-quan-thac-datanla" => "falls_1",
                "xe-truot-thac-1" => "xe-truot-thac-1-khu-hoi",
                "xe-truot-thac-3" => "xe-truot-thac-3-khu-hoi",
                _ => slug
            };
            void Add(string field, string value, string? suffix = null) =>
                result.Add(new(field, scope, value, url, suffix ?? locator));
            foreach (var line in lines)
            {
                var time = Match(line, @"^(?:[-–]\s*)?(Giờ mở cửa|Giờ nhận khách)\s*:\s*(\d{1,2})[h:](\d{2})\s*[-–]\s*(\d{1,2})[h:](\d{2})[.\s]*$");
                if (time.Success && Clock(time, 2) is string start && Clock(time, 4) is string end &&
                    string.CompareOrdinal(start, end) < 0)
                    Add(time.Groups[1].Value.Equals("Giờ mở cửa", StringComparison.OrdinalIgnoreCase) ? "opening_hours" : "admission_window", $"{start}–{end}");
                if (slug == "ve-tham-quan-thac-datanla" && Match(line, @"đi bộ.+1\s*km.+200\s*bậc").Success)
                    Add("walking_access", "Đường xuống Thác 1 khoảng 1 km, 200 bậc thang");
                if (slug == "xe-truot-thac-1-mot-chieu" && Match(line, @"cổng khu vực Xe trượt 1").Success)
                    Add("entrance_reference", "Có nhắc đến cổng khu Xe trượt Thác 1");
                if (url != Tickets)
                {
                    var price = Match(line, @"^[-–]?\s*Giá vé(?: tham quan)?\s*:(.+)$");
                    if (price.Success)
                    {
                        foreach (Match item in Regex.Matches(price.Groups[1].Value, @"([0-9]+(?:[.,][0-9]{3})*)\s*(?:VNĐ|VND|đ)\s*/\s*(trẻ em|người lớn|khách)", RegexOptions.IgnoreCase, RegexTimeout))
                        {
                            var participant = item.Groups[2].Value.ToLowerInvariant() switch { "trẻ em" => "child", "người lớn" => "adult", _ => "guest" };
                            if (int.TryParse(item.Groups[1].Value.Replace(".", "").Replace(",", ""), out var amount) && amount > 0)
                                Add("price_" + participant, amount.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }
            }
            if (url == Tickets && Number(row, "is_maintenance") == 0)
            {
                if (Number(row, "price") is > 0 and var adult) Add("price_adult", adult.ToString(CultureInfo.InvariantCulture), $"products[slug={slug}].price");
                if (Number(row, "price_child") is > 0 and var child) Add("price_child", child.ToString(CultureInfo.InvariantCulture), $"products[slug={slug}].price_child");
            }
        }
        return result.Distinct().ToArray();
    }

    private static IEnumerable<string> Lines(string html) =>
        Regex.Split(html, @"<(?:br\b[^>]*|/p|/li)\s*>", RegexOptions.IgnoreCase, RegexTimeout)
            .Select(AddressSourceParser.Text).Where(s => s.Length > 0);

    private static string? Clock(Match time, int start)
    {
        var hour = int.Parse(time.Groups[start].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(time.Groups[start + 1].Value, CultureInfo.InvariantCulture);
        return hour < 24 && minute < 60 ? $"{hour:D2}:{minute:D2}" : null;
    }

    public static DatanlaFinding[] Findings(IEnumerable<DatanlaObservation> observations)
    {
        var groups = observations.GroupBy(x => (x.Field, x.Scope)).Select(g =>
        {
            var missing = g.Key.Field switch
            {
                "opening_hours" => new[] { "effective_dates", "weekly_schedule", "last_admission" },
                "admission_window" => new[] { "effective_dates", "weekly_schedule" },
                "walking_access" or "entrance_reference" => new[] { "coordinates", "taxi_dropoff", "access_conditions" },
                _ => new[] { "effective_dates", "participant_rules", "tax_and_fees" }
            };
            var values = g.Distinct().OrderBy(x => x.Url, StringComparer.Ordinal).ThenBy(x => x.Value, StringComparer.Ordinal).ToArray();
            return new DatanlaFinding(g.Key.Field, g.Key.Scope, values.Select(x => x.Value).Distinct().Count() > 1 ? "conflict" : "needs_review", missing, values);
        }).ToList();
        groups.Add(new("taxi_dropoff", "site", "unknown", ["coordinates", "taxi_dropoff", "access_conditions"], []));
        return groups.OrderBy(g => g.Scope, StringComparer.Ordinal).ThenBy(g => g.Field, StringComparer.Ordinal).ToArray();
    }
}
