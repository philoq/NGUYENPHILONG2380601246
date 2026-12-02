using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

// Identity/representative coordinates only: this does not verify roads, access or opening hours.
public sealed class PlannerPlaceBinding(TravelPlannerDbContext db, KgApprovedPlaceFields? supplements = null)
{
    public static string PlaceLabel(string name,string address)
    {
        name=name.Trim();address=address.Trim();
        if(address.Length==0)return name;
        if(name.Equals(address,StringComparison.OrdinalIgnoreCase) || name.EndsWith(" — "+address,StringComparison.OrdinalIgnoreCase))return name;
        var suffix=" — "+address.Split(',')[0].Trim();
        if(name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))name=name[..^suffix.Length].TrimEnd();
        return string.Join(", ",new[]{name,address}.Where(v=>v.Length>0));
    }
    public static AiPlanningContext? ReadContext(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<AiPlanningContext>(json); }
        catch (System.Text.Json.JsonException) { return null; }
    }
    public async Task<List<AiPlanningPlace>> ResolveInput(AiItineraryRequest input)
    {
        if (input.AccommodationCatalogId.HasValue && !string.IsNullOrEmpty(input.AccommodationGooglePlaceId) ||
            input.ArrivalCatalogId.HasValue && !string.IsNullOrEmpty(input.ArrivalGooglePlaceId) ||
            input.DepartureCatalogId.HasValue && !string.IsNullOrEmpty(input.DepartureGooglePlaceId))
            throw new ArgumentException("Mỗi vị trí chỉ được chọn một mã địa điểm từ danh mục hoặc Google.");
        var selections = new[] { ("accommodation", input.AccommodationCatalogId),
            ("arrival", input.ArrivalCatalogId), ("departure", input.DepartureCatalogId) };
        if (selections.Any(s => s.Item2 is <= 0)) throw new ArgumentException("Mã danh mục địa điểm không hợp lệ.");
        var ids = selections.Where(s => s.Item2.HasValue).Select(s => s.Item2!.Value).Distinct().ToArray();
        if (ids.Length == 0) return new();
        var city = LocationCatalogService.Key(input.Destination);
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location)
            .Where(e => ids.Contains(e.Id) && e.IsActive && e.Status == "approved" && e.CityKey == city).ToArrayAsync();
        if (entries.Length != ids.Length)
            throw new ArgumentException("Địa điểm đã chọn không còn được duyệt, không hoạt động hoặc khác điểm đến. Hãy chọn lại trong danh mục.");
        var effective = supplements == null ? new Dictionary<int, EffectivePlaceFields>() : await supplements.Resolve(entries);
        var result = selections.Where(s => s.Item2.HasValue).Select(s =>
        {
            var e = entries.Single(e => e.Id == s.Item2);
            var p = effective.GetValueOrDefault(e.Id);
            var lat = p == null ? e.Location.Latitude : p.Latitude; var lon = p == null ? e.Location.Longitude : p.Longitude;
            var coordinates = Coordinates(lat, lon);
            return new AiPlanningPlace(s.Item1, e.Id, e.LocationId, e.Location.Name, p?.Address ?? e.Location.Address ?? "",
                coordinates ? lat : null, coordinates ? lon : null,
                coordinates ? (p?.Proofs.Any(f => f.Field == "photon.latitude") == true ? "reviewed_photon_representative" : "catalog_representative") : "unknown", e.SourceUrl, e.Revision, p?.Proofs);
        }).ToList();
        string? Label(string role)
        {
            if (result.FirstOrDefault(p => p.Role == role) is not { } p) return null;
            var label = PlaceLabel(p.Name,p.Address);
            return label[..Math.Min(200, label.Length)];
        }
        if (input.AccommodationCatalogId.HasValue) input.Accommodation = Label("accommodation");
        if (input.ArrivalCatalogId.HasValue) input.ArrivalPlace = Label("arrival");
        if (input.DepartureCatalogId.HasValue) input.DeparturePlace = Label("departure");
        return result;
    }

    public async Task Apply(AiItineraryRequest? input, AiItineraryResponse plan, bool generatedByCuratedPlanner = false)
    {
        plan.SelectedPlaces = input == null ? new() : await ResolveInput(input);
        plan.PlanningInput = input;
        var city = input == null ? null : LocationCatalogService.Key(input.Destination);
        var destinations = plan.Days.SelectMany(d => d.Destinations).ToArray();
        var ids = new HashSet<int>();
        foreach (var d in destinations)
        {
            d.LocationId = null;
            d.SupplementalProofs = null; // Never trust provenance submitted by a client.
            if (d.PlaceId?.StartsWith("catalog:", StringComparison.Ordinal) != true) continue;
            if (!int.TryParse(d.PlaceId[8..], out var id) || id <= 0) throw new ArgumentException("Mã địa điểm tham quan không hợp lệ.");
            ids.Add(id);
        }
        var entries = await db.LocationCatalogEntries.AsNoTracking().Include(e => e.Location)
            .Where(e => e.IsActive && e.Status == "approved" && (city == null || e.CityKey == city) &&
                (ids.Contains(e.Id) || generatedByCuratedPlanner)).Take(501).ToArrayAsync();
        if (entries.Length > 500) throw new ArgumentException("Danh mục quá lớn cho phạm vi lập lịch hiện tại.");
        var effective = supplements == null ? new Dictionary<int, EffectivePlaceFields>() : await supplements.Resolve(entries);
        foreach (var d in destinations.Where(d => d.ActivityType == "visit" || string.IsNullOrWhiteSpace(d.ActivityType) || d.PlaceId?.StartsWith("catalog:",StringComparison.Ordinal)==true))
        {
            var explicitId = d.PlaceId?.StartsWith("catalog:", StringComparison.Ordinal) == true;
            var matches = entries.Where(e => explicitId ? d.PlaceId == "catalog:" + e.Id :
                generatedByCuratedPlanner && PlaceNameSearch.Key(e.Location.Name) == PlaceNameSearch.Key(d.LocationName)).ToArray();
            if (matches.Length != 1)
            {
                if (explicitId) throw new ArgumentException("Địa điểm tham quan không còn hợp lệ. Hãy tạo lại lịch.");
                // Do not persist client-proposed coordinates as a new unverified canonical place.
                d.Latitude = null; d.Longitude = null;
                continue;
            }
            var e = matches[0];
            if (!PlaceNameSearch.Matches(d.LocationName, e.Location.Name, true))
                throw new ArgumentException("Tên địa điểm không khớp mã danh mục. Hãy tạo lại lịch.");
            d.PlaceId = "catalog:" + e.Id; d.LocationId = e.LocationId;
            var p = effective.GetValueOrDefault(e.Id);
            d.LocationName = e.Location.Name; d.Address = p?.Address ?? e.Location.Address ?? "";
            d.SourceUrl = e.SourceUrl; d.SourceReviewedOn = e.SourceReviewedOn?.ToString("yyyy-MM-dd");
            var lat = p == null ? e.Location.Latitude : p.Latitude; var lon = p == null ? e.Location.Longitude : p.Longitude;
            var coordinates = Coordinates(lat, lon);
            d.Latitude = coordinates ? lat : null; d.Longitude = coordinates ? lon : null;
            d.SupplementalProofs = p?.Proofs;
        }
    }

    private static bool Coordinates(double? lat, double? lon) => lat.HasValue && lon.HasValue &&
        double.IsFinite(lat.Value) && double.IsFinite(lon.Value) && Math.Abs(lat.Value) <= 90 && Math.Abs(lon.Value) <= 180;
}
