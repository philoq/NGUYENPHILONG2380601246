using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

// Keep authorization in the database query, including list and child-ID endpoints.
internal static class TripReadAccess
{
    public static IQueryable<Itinerary> Participating(this IQueryable<Itinerary> trips, int userId) =>
        trips.Where(i => userId > 0 && (i.OwnerId == userId ||
            i.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted")));

    public static IQueryable<Itinerary> Readable(this IQueryable<Itinerary> trips, int userId) =>
        trips.Where(i => userId > 0 && (i.IsPublic == true || i.OwnerId == userId ||
            i.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted")));
}
