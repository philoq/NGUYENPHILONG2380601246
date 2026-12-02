using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

internal static class AutomaticRouteChecks
{
    public static void Run()
    {
        var ids = new[] { "hotel", "market", "linh-son", "domaine", "cafe-tung", "la-viet", "datanla", "truc-lam", "tuyen-lam", "linh-phuoc", "station", "xuan-huong" };
        var routing = new DalatRouteContext();
        foreach (var id in ids) routing.Points[id] = new(id, "Test", 11.94, 108.43, "node", 1);
        foreach (var from in ids)
        foreach (var to in ids) routing.Minutes[(from, to)] = 20;
        routing.Hours["truc-lam"] = new() { (420, 690), (810, 1020) };
        var request = new AiItineraryRequest { NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "11:00", DepartureTime = "10:00", CheckInTime = "14:00", CheckOutTime = "12:00" };
        var trip = CuratedDalatPlanner.Plan(request, routing);
        if (!trip.Days[0].Destinations.Any(d => d.ActivityType == "visit" && d.ExpectedArrivalTime == "14:50"))
            throw new Exception("Route matrix must change scheduled arrival rather than only annotate it");
        if (trip.EstimatedActivityTotal != 920000 || !trip.PlanningMethod!.Contains("tự động"))
            throw new Exception("Automatic route planning must preserve meals and expose its status");
        var lastBreakfast = trip.Days[2].Destinations.Single(d => d.LocationName == "Ăn sáng");
        if (lastBreakfast.DurationMinutes != 30 || !lastBreakfast.Notes.Contains("Bữa sáng gọn") ||
            !trip.Days[2].Destinations.Any(d => d.LocationName == "Thu xếp hành lý" && d.DurationMinutes == 30))
            throw new Exception("Early departure must retain an explicit quick breakfast plus separate packing and checkout");
        foreach (var day in trip.Days)
        {
            var previousEnd = 0d;
            foreach (var item in day.Destinations)
            {
                var start = TimeSpan.Parse(item.ExpectedArrivalTime).TotalMinutes;
                if (start < previousEnd) throw new Exception("Automatic routing overlaps a fixed activity");
                previousEnd = start + (item.DurationMinutes ?? 0);
                if (item.PlaceId == "truc-lam" && !routing.Hours["truc-lam"].Any(w => start >= w.Start && previousEnd <= w.End))
                    throw new Exception("Visit crosses opening-hours break");
            }
        }
        foreach (var from in ids)
        foreach (var to in ids) routing.Minutes[(from, to)] = 500;
        var tooFar = CuratedDalatPlanner.Plan(request, routing);
        if (tooFar.Days.SelectMany(d => d.Destinations).Any(d => d.ActivityType == "visit"))
            throw new Exception("Impossible routes must reduce sightseeing rather than violate appointments");
        var fallback = CuratedDalatPlanner.Plan(request, new DalatRouteContext());
        if (!fallback.Days.SelectMany(d => d.Destinations).Any(d => d.ActivityType == "visit") || !fallback.PlanningMethod!.Contains("dự phòng"))
            throw new Exception("Provider failure must keep a labeled fallback schedule");
        var daily = DalatRouteContext.DailyHours("Mo-Su 07:00-11:30, 13:30-17:00");
        if (daily?.Count != 2 || DalatRouteContext.DailyHours("Mo-Fr 08:00-17:00; PH off") != null || DalatRouteContext.DailyHours("22:00-02:00") != null)
            throw new Exception("Unsupported hours must remain unknown rather than guessed");
        var rounding = new DalatRouteContext();
        rounding.Hours["test"] = new() { (800, 899) };
        if (rounding.StartWithinHours("unknown", 794, 60) != 795 || rounding.StartWithinHours("test", 838, 60) != 10000)
            throw new Exception("Rounding must go up and recheck the entire opening window");
        foreach (var from in ids)
        foreach (var to in ids) routing.Minutes[(from, to)] = 14;
        var roundedTrip = CuratedDalatPlanner.Plan(request, routing);
        if (roundedTrip.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit")
            .Any(d => TimeSpan.Parse(d.ExpectedArrivalTime).TotalMinutes % 5 != 0))
            throw new Exception("Routed visit times must use five-minute marks");
        var specific = new MapPlace("Là Em Boutique Villa", "14/2, Ba Tháng Tư, Đà Lạt", 11.94, 108.43, "node", 2, "14/2", "Ba Tháng Tư");
        var streetOnly = new MapPlace("Hẻm 14 Đường 3 Tháng 4", "Đà Lạt", 11.94, 108.43, "way", 3);
        var differentHouse = specific with { OsmId = 4, HouseNumber = "142" };
        if (AutomaticDalatRoutes.MatchPlace("14/2 Đường 3/4, Đà Lạt", new[] { specific }) != specific)
            throw new Exception("Street date alias must match without removing house-number slashes");
        var centroid = new MapCatalogPoint("lake", "Lake", 11.94, 108.43, "relation", 1,
            "area_center", "https://www.openstreetmap.org/relation/1", "2026-10-18", "unverified", null, null, null, null, null);
        if (centroid.CanRoute || (centroid with { AccessStatus = "verified" }).CanRoute)
            throw new Exception("Centroid must not route without documented vehicle access");
        var entrance = centroid with { AccessStatus = "verified", AccessLatitude = 11.93, AccessLongitude = 108.42,
            AccessSourceUrl = "https://example.org/entrance", AccessReviewedOn = "2026-10-19", AccessVehicle = "car" };
        if (!entrance.CanRoute || entrance.RoutingPoint.Latitude != 11.93 || entrance.DisplayPoint.Latitude != 11.94)
            throw new Exception("Routing access must remain separate from display coordinate");
        if (AutomaticDalatRoutes.MatchPlace("14/2 3 Tháng 4, Đà Lạt", new[] { specific, streetOnly, differentHouse }) != specific ||
            AutomaticDalatRoutes.MatchPlace("14/2 3 Tháng 4, Đà Lạt", new[] { streetOnly, differentHouse }) != null ||
            AutomaticDalatRoutes.MatchPlace("Là Em Boutique Villa, 14/2 3 Tháng 4", new[] { differentHouse }) != null ||
            AutomaticDalatRoutes.MatchPlace("14/2 3 Tháng 4", new[] { specific, specific with { OsmId = 5 } }) != null)
            throw new Exception("Address matching must retain house slashes, reject street-only matches and ambiguity");
        routing.Minutes[("arrival", "hotel")] = 80;
        routing.Minutes[("hotel", "departure")] = 100;
        if (routing.ArrivalBuffer != 110 || routing.DepartureBuffer != 130) throw new Exception("Terminal transfer buffers ignore routing");
        Console.WriteLine("PASS: Automatic route times affect schedule; long trips reduce stops; fixed appointments, meals, opening breaks and fallback preserved.");
    }
}
