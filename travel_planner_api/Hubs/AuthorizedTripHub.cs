using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Hubs;

[Authorize]
public abstract class AuthorizedTripHub : Hub
{
    protected readonly TravelPlannerDbContext Database;
    protected readonly TripConnectionRegistry Connections;
    protected AuthorizedTripHub(TravelPlannerDbContext database, TripConnectionRegistry connections)
    {
        Database = database;
        Connections = connections;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Connections.Disconnect(GetType().Name, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    protected async Task<(string TripId, User User, string Role)> RequireMembership(string tripId)
    {
        if (!int.TryParse(tripId, out var id) || id <= 0 ||
            !int.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            throw new HubException("Danh tính hoặc mã chuyến đi không hợp lệ.");
        var itinerary = await Database.Itineraries.AsNoTracking().FirstOrDefaultAsync(i => i.ItineraryId == id);
        var member = await Database.ItineraryMembers.AsNoTracking()
            .FirstOrDefaultAsync(m => m.ItineraryId == id && m.UserId == userId && m.Status == "Accepted");
        var user = await Database.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId);
        if (itinerary == null || user == null || (itinerary.OwnerId != userId && member == null))
            throw new HubException("Bạn không phải thành viên của chuyến đi.");
        return (id.ToString(), user, itinerary.OwnerId == userId ? "Owner" : member!.Role ?? "Member");
    }

    protected static string CanonicalTripId(string tripId) =>
        int.TryParse(tripId, out var id) && id > 0 ? id.ToString() : throw new HubException("Mã chuyến đi không hợp lệ.");
}
