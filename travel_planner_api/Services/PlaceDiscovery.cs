using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

public sealed record DiscoveryPlace(string Name, string Locality, string OsmUrl, CatalogDraft Draft,
    string? WebsiteUrl = null, string? ReferenceUrl = null);
public sealed record DiscoveryResult(DiscoveryPlace[] Items, string? SourceError = null, int? RetryAfterSeconds = null);

public sealed class PlaceDiscovery(TravelPlannerDbContext db, CatalogAccess access, PhotonClient photon, IHttpClientFactory clients)
{
    private sealed record Candidate(string Type, long Id, string Name, string District, string City, string HouseNumber, string Street)
    {
        public string OsmUrl => $"https://www.openstreetmap.org/{Type}/{Id}";
    }

    private sealed record SourceDetails(string? Website, string? Reference, string[] Aliases);

    public async Task<DiscoveryResult> Search(string city, string kind, string keyword, CancellationToken ct)
    {
        access.RequireEditor();
        city = city.Trim();
        keyword = keyword.Trim();
        if (city.Length is < 2 or > 80 || keyword.Length is < 2 or > 80 ||
            LocationCatalogService.Key(city).Length < 2 || LocationCatalogService.Key(keyword).Length < 2)
            throw new ArgumentException("Nhập thành phố và từ khóa từ 2 đến 80 ký tự.");

        var cityKey = CityKey(city);
        var topic = LocationCatalogService.Key(keyword);
        var isPagoda = kind == "attraction" && topic == "chua";
        string[] tags = kind switch
        {
            "attraction" when isPagoda => ["amenity:place_of_worship", "amenity:monastery"],
            "attraction" => ["tourism:attraction", "tourism:museum", "tourism:viewpoint", "tourism:gallery",
                "tourism:zoo", "tourism:theme_park", "amenity:place_of_worship", "amenity:monastery", "historic", "leisure:park", "leisure:garden", "waterway:waterfall"],
            "restaurant" => ["amenity:restaurant", "amenity:fast_food"],
            "cafe" => ["amenity:cafe"],
            "hotel" => ["tourism:hotel", "tourism:hostel", "tourism:guest_house", "tourism:motel", "tourism:resort"],
            "transport" => ["amenity:bus_station", "railway:station", "aeroway:aerodrome", "amenity:ferry_terminal"],
            _ => throw new ArgumentException("Chọn một loại địa điểm hợp lệ.")
        };

        var entries = db.LocationCatalogEntries.AsNoTracking().Where(entry => entry.CityKey == cityKey);
        var catalogNames = await entries.Select(entry => entry.NormalizedName)
            .Concat(entries.SelectMany(entry => entry.Aliases.Select(alias => alias.NormalizedName))).ToListAsync(ct);
        var catalogSources = await entries.Select(entry => entry.SourceUrl).ToListAsync(ct);
        var knownNames = catalogNames.ToHashSet(StringComparer.Ordinal);
        var knownSources = catalogSources.Select(url => url.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (fetch, cached) = await photon.Discover($"{keyword} {city}", tags, ct);
        if (fetch.Body is null || fetch.ErrorCode is not null)
            return new([], fetch.ErrorCode ?? "source_unavailable", fetch.RetryAfterSeconds);

        Candidate[] candidates;
        try
        {
            using var doc = JsonDocument.Parse(fetch.Body, new JsonDocumentOptions { MaxDepth = 24 });
            if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
                return new([], "invalid_source_response");
            candidates = features.EnumerateArray()
                .Select(feature => ReadCandidate(feature, cityKey, tags, isPagoda))
                .OfType<Candidate>()
                .Where(place => !knownNames.Contains(LocationCatalogService.Key(place.Name)) && !knownSources.Contains(place.OsmUrl))
                .DistinctBy(place => place.OsmUrl)
                .DistinctBy(place => (LocationCatalogService.Key(place.Name), LocationCatalogService.Key(place.District)))
                .Take(10).ToArray();
            if (!cached) photon.Remember(fetch);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new([], "invalid_source_response");
        }

        var details = await ReadSourceDetails(candidates, ct);
        return new(candidates.Select(place =>
        {
            details.TryGetValue((place.Type, place.Id), out var source);
            var locality = string.IsNullOrWhiteSpace(place.District) || CityKey(place.District) == CityKey(place.City)
                ? place.City : $"{place.District}, {place.City}";
            var streetAddress = string.Join(" ", new[] { place.HouseNumber, place.Street }.Where(part => part.Length > 0));
            var draft = new CatalogDraft
            {
                Name = place.Name,
                Address = streetAddress.Length > 0 ? $"{streetAddress}, {locality}" : locality,
                City = place.City,
                Kind = kind,
                Aliases = source?.Aliases ?? [],
                SourceUrl = place.OsmUrl,
                SourceReviewedOn = DateOnly.FromDateTime(fetch.FetchedAt.UtcDateTime),
                VerificationScope = "name_only",
                SeedKey = $"osm:{place.Type}:{place.Id}"
            };
            return new DiscoveryPlace(place.Name, locality, place.OsmUrl, draft, source?.Website, source?.Reference);
        }).ToArray());
    }

    private static Candidate? ReadCandidate(JsonElement feature, string cityKey, string[] tags, bool isPagoda)
    {
        if (!feature.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
            return null;
        var name = Read(properties, "name");
        var city = Read(properties, "city");
        var district = Read(properties, "district");
        var state = Read(properties, "state");
        if (name.Length > 255 || LocationCatalogService.Key(name).Length < 2 || !Read(properties, "countrycode").Equals("VN", StringComparison.OrdinalIgnoreCase) ||
            (CityKey(city) != cityKey && CityKey(district) != cityKey && CityKey(state) != cityKey))
            return null;

        var key = Read(properties, "osm_key");
        var value = Read(properties, "osm_value");
        if (!tags.Contains(key) && !tags.Contains($"{key}:{value}"))
            return null;
        var nameKey = LocationCatalogService.Key(name);
        if (isPagoda && !nameKey.StartsWith("chua") && !nameKey.StartsWith("thienvien") &&
            !nameKey.StartsWith("tinhxa") && !nameKey.StartsWith("tuvien"))
            return null;

        var type = Read(properties, "osm_type") switch { "N" => "node", "W" => "way", "R" => "relation", _ => null };
        if (type is null || !properties.TryGetProperty("osm_id", out var id) || id.ValueKind != JsonValueKind.Number ||
            !id.TryGetInt64(out var number) || number <= 0)
            return null;
        var region = city.Length > 0 ? city : state.Length > 0 ? state : district;
        var houseNumber = Read(properties, "housenumber");
        var street = Read(properties, "street");
        if (region.Length is 0 or > 100 || district.Length > 100 || street.Length > 200 || houseNumber.Length > 40)
            return null;
        return new(type, number, name, district, region, houseNumber, street);
    }

    private async Task<Dictionary<(string Type, long Id), SourceDetails>> ReadSourceDetails(Candidate[] candidates, CancellationToken ct)
    {
        using var client = clients.CreateClient("OsmDiscovery");
        var results = await Task.WhenAll(candidates.GroupBy(place => place.Type)
            .Select(async group =>
            {
                try
                {
                    var collection = group.Key + "s";
                    var ids = string.Join(",", group.Select(place => place.Id));
                    using var request = new HttpRequestMessage(HttpMethod.Get,
                        $"https://api.openstreetmap.org/api/0.6/{collection}.json?{collection}={ids}");
                    request.Headers.UserAgent.ParseAdd("TravelPlannerAdmin/1.0");
                    using var response = await client.SendAsync(request, ct);
                    if (!response.IsSuccessStatusCode) return [];
                    await using var body = await response.Content.ReadAsStreamAsync(ct);
                    using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
                    var allowed = group.ToDictionary(place => place.Id);
                    var details = new List<((string, long) Key, SourceDetails Value)>();
                    foreach (var element in doc.RootElement.GetProperty("elements").EnumerateArray())
                    {
                        if (Read(element, "type") != group.Key || !element.GetProperty("id").TryGetInt64(out var id) ||
                            !allowed.Remove(id, out var place) || !element.TryGetProperty("tags", out var tags))
                            continue;
                        var website = Website(Read(tags, "website")) ?? Website(Read(tags, "contact:website"));
                        var reference = Wikipedia(Read(tags, "wikipedia"));
                        var wikidata = Read(tags, "wikidata");
                        if (reference is null && WikidataClient.IsQid(wikidata))
                            reference = $"https://www.wikidata.org/wiki/{wikidata}";
                        var nameKey = LocationCatalogService.Key(place.Name);
                        var aliases = new[] { "name", "name:vi", "name:en", "alt_name", "official_name" }
                            .SelectMany(field => Read(tags, field).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                            .Where(alias => alias.Length <= 255 && LocationCatalogService.Key(alias) is { Length: >= 2 } key && key != nameKey)
                            .DistinctBy(LocationCatalogService.Key).Take(20).ToArray();
                        details.Add(((group.Key, id), new(website, reference, aliases)));
                    }
                    return details;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return []; }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or IOException)
                {
                    return [];
                }
            }));
        return results.SelectMany(result => result).ToDictionary(entry => entry.Key, entry => entry.Value);
    }

    private static string Read(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim() : "";

    private static string CityKey(string city)
    {
        const string prefix = "thanhpho";
        var normalized = LocationCatalogService.Key(city);
        return normalized.StartsWith(prefix, StringComparison.Ordinal) ? normalized[prefix.Length..] : normalized;
    }

    private static string? Website(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.UserInfo.Length == 0 && uri.HostNameType == UriHostNameType.Dns && uri.Host.Contains('.') ? uri.AbsoluteUri : null;

    private static string? Wikipedia(string tag)
    {
        var parts = tag.Split(':', 2);
        return parts.Length == 2 && parts[0].Length is >= 2 and <= 12 && parts[0].All(c => c is >= 'a' and <= 'z' or '-') &&
            parts[1].Length > 0 ? $"https://{parts[0]}.wikipedia.org/wiki/{Uri.EscapeDataString(parts[1].Replace(' ', '_'))}" : null;
    }
}
