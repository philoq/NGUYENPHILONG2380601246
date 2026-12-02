using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

internal sealed record DalatPlannerCatalogEntry(int Id, string Name, string Address, string Kind,
    double? Latitude, double? Longitude, string SourceUrl, DateOnly? SourceReviewedOn, int? SuggestedMinutes);

internal static class DalatPlannerCatalog
{
    public static async Task<DalatPlannerCatalogEntry[]> Load(TravelPlannerDbContext db, KgApprovedPlaceFields? supplements, CancellationToken ct = default)
    {
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location)
            .Where(e => e.Status == "approved" && e.IsActive && e.CityKey == "dalat" &&
                (e.Kind == "attraction" || e.Kind == "cafe"))
            .OrderBy(e => e.Id).Take(100).ToListAsync(ct);
        var effective = supplements == null ? new Dictionary<int, EffectivePlaceFields>() : await supplements.Resolve(entries, ct);
        return entries.Select(e =>
        {
            var fields = effective.GetValueOrDefault(e.Id);
            return new DalatPlannerCatalogEntry(e.Id, e.Location.Name, fields?.Address ?? e.Location.Address ?? "", e.Kind,
                fields == null ? e.Location.Latitude : fields.Latitude, fields == null ? e.Location.Longitude : fields.Longitude,
                e.SourceUrl, e.SourceReviewedOn, e.SuggestedMinutes);
        }).ToArray();
    }

    public static CuratedDalatPlanner.PublishedPlace[] Located(IEnumerable<DalatPlannerCatalogEntry> entries) =>
        entries.Where(e => e.Latitude.HasValue && e.Longitude.HasValue)
            .Select(e => new CuratedDalatPlanner.PublishedPlace(e.Id, e.Name, e.Address, e.Kind, e.Latitude!.Value,
                e.Longitude!.Value, e.SourceUrl, e.SourceReviewedOn?.ToString("yyyy-MM-dd") ?? "", e.SuggestedMinutes)).ToArray();
}
