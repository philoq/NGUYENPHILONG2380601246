using System.Text.Json;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

public static class DanangCatalogReview
{
    public sealed record Observation(string Field, string State, string Value, string SourceUrl, string Locator);
    public sealed record Place(string Key, string Name, int? CatalogId, string? EntranceAddress,
        double? Latitude, double? Longitude, KgReportedHours ReportedHours, Observation[] Observations);
    public sealed record Preview(string City, string CityKey, DateTimeOffset CheckedAt, Place[] Places);
    public sealed record ReviewEvidence(DateTimeOffset CheckedAt, string? EntranceAddress, Observation[] Observations);

    private static readonly Lazy<Preview> Data = new(() =>
    {
        using var stream = typeof(DanangCatalogReview).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.danang-museum-review.json")
            ?? throw new InvalidDataException("Thiếu hồ sơ xem trước Đà Nẵng.");
        return JsonSerializer.Deserialize<Preview>(stream, KgOperatingReview.Json)
            ?? throw new InvalidDataException("Hồ sơ xem trước Đà Nẵng không hợp lệ.");
    });

    public static Preview Load() => Data.Value;

    public static CatalogDraft[] Drafts()
    {
        var preview = Load();
        return preview.Places.Select(place =>
        {
            var site = place.Observations.Single(o => o.Field == "site_address");
            return new CatalogDraft
            {
                SeedKey = place.Key,
                Name = place.Name,
                Address = site.Value,
                City = preview.City,
                Area = "Hải Châu",
                Kind = "attraction",
                SourceUrl = site.SourceUrl,
                SourceReviewedOn = DateOnly.FromDateTime(preview.CheckedAt.Date),
                VerificationScope = "name_address",
                Aliases = place.Key == "danang-museum-main"
                    ? ["Bảo tàng Đà Nẵng cơ sở 1", "Da Nang Museum Branch 1"]
                    : ["Da Nang Fine Arts Museum"]
            };
        }).ToArray();
    }

    internal static ReviewEvidence? ForEntry(LocationCatalogEntry entry)
    {
        if (entry.Status is not ("pending" or "approved") || !entry.IsActive || entry.CityKey != "danang") return null;
        var preview = Load();
        var match = preview.Places.SingleOrDefault(p => p.Key == entry.SeedKey &&
            LocationCatalogService.Key(p.Name) == entry.NormalizedName);
        if (match == null) return null;
        var site = match.Observations.Single(o => o.Field == "site_address");
        if (entry.Location.Address != site.Value || entry.SourceUrl != site.SourceUrl) return null;
        return new(preview.CheckedAt, match.EntranceAddress, match.Observations);
    }
}
