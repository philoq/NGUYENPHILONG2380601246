using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgPlannerReadinessRow(int CatalogId, string Name, string? SchedulerKey, string? HoldReason,
    bool Retrieved, bool IdentityCaution, bool ModelEligible, string Hours, string Price, string Access);

public sealed record KgPlannerReadinessReport(DateOnly VisitDate, DateTimeOffset CheckedAt, string KnowledgeStatus,
    int CatalogTotal, int[] RetrievedCatalogIds, int[] RankingCatalogIds, PlannerPoolPlace[] SchedulerPool, KgPlannerReadinessRow[] Rows);

public sealed class KgPlannerReadiness(TravelPlannerDbContext db, KgApprovedPlaceFields supplements,
    KgPlannerCandidates candidates, KgVisitValidation visits, KgPlannerValidation validation, KgRouting routes)
{
    public static AiItineraryRequest Sample(DateOnly date) => new()
    {
        Destination = "Đà Lạt", StartDate = date, NumberOfDays = 1, NumberOfPeople = 2,
        ArrivalTime = "06:00", DepartureTime = "21:00", Transport = "taxi"
    };

    public async Task<KgPlannerReadinessReport> Read(DateOnly date, CancellationToken ct)
    {
        if (date.Year is < 2000 or > 2098) throw new ArgumentException("Chọn ngày từ năm 2000 đến 2098.");
        var input = Sample(date);
        var now = DateTimeOffset.UtcNow;
        var approved = await DalatPlannerCatalog.Load(db, supplements, ct);
        var selection = await candidates.Retrieve(input, ct);
        var byId = selection.Candidates.ToDictionary(c => c.CatalogId);
        var operationNames = selection.Status == "available"
            ? approved.Where(p => byId.GetValueOrDefault(p.Id)?.OperationRisk == true).Select(p => p.Name).ToArray()
            : [];
        var plan = CuratedDalatPlanner.Plan(input, published: DalatPlannerCatalog.Located(approved),
            candidatePriority: selection.Candidates.Select(c => c.Name).ToArray(), operationRiskNames: operationNames);

        // Preset places resolve by the same unique approved name used after production scheduling.
        var names = await db.LocationCatalogEntries.AsNoTracking()
            .Where(e => e.IsActive && e.Status == "approved" && e.CityKey == "dalat")
            .Select(e => new { e.Id, e.Kind, e.Location.Name }).Take(501).ToArrayAsync(ct);
        if (names.Length > 500) throw new ArgumentException("Danh mục quá lớn cho phạm vi lập lịch hiện tại.");
        var approvedNames = names.GroupBy(e => PlaceNameSearch.Key(e.Name)).ToDictionary(g => g.Key, g => g.ToArray());
        var catalogTotal = names.Count(e => e.Kind is "attraction" or "cafe");
        var sampleArrival = new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));
        var rows = new List<KgPlannerReadinessRow>();
        foreach (var place in approved)
        {
            var match = plan.PlannerPool.FirstOrDefault(p => p.PlaceKey == "catalog:" + place.Id);
            var key = PlaceNameSearch.Key(place.Name);
            if (match == null && approvedNames[key].Length == 1)
                match = plan.PlannerPool.FirstOrDefault(p => !p.PlaceKey.StartsWith("catalog:", StringComparison.Ordinal)
                    && PlaceNameSearch.Key(p.Name) == key);

            var hold = match == null ? CatalogHold(place) : match.HoldReason;
            var candidate = byId.GetValueOrDefault(place.Id);
            var hours = "unknown"; var price = "unknown"; var access = "unknown";
            if (selection.Status == "available" && candidate?.EntityId is Guid entityId)
            {
                var visit = await visits.ForPlanner(entityId, new(sampleArrival, 60), ct);
                hours = visit.Result.HoursStatus;
                price = (await validation.Price(entityId, date, input.NumberOfPeople, ct)).Status;
                access = await routes.PlannerAccessStatus(entityId, "car", sampleArrival, ct);
            }
            rows.Add(new(place.Id, place.Name, match?.PlaceKey, hold, candidate != null,
                candidate?.IdentityRisk == true, candidate?.ModelEligible == true, hours, price, access));
        }

        return new(date, now, selection.Status, catalogTotal, selection.Candidates.Select(c => c.CatalogId).ToArray(),
            GeminiService.RankingCandidates(selection.Candidates).Select(c => c.CatalogId).ToArray(), plan.PlannerPool, rows.ToArray());
    }

    private static string CatalogHold(DalatPlannerCatalogEntry place)
    {
        if (!place.Latitude.HasValue || !place.Longitude.HasValue) return "missing_coordinates";
        if (!double.IsFinite(place.Latitude.Value) || !double.IsFinite(place.Longitude.Value)
            || place.Latitude is < 11.75 or > 12.1 || place.Longitude is < 108.25 or > 108.65) return "outside_catalog_bounds";
        return "duplicate_or_unbound_name";
    }
}
