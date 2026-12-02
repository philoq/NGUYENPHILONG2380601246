using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Hubs
{
    [Microsoft.AspNetCore.Authorization.Authorize]
    public class LocationHub : AuthorizedTripHub
    {
        public LocationHub(TravelPlannerAPI.Models.TravelPlannerDbContext database, TripConnectionRegistry connections) : base(database, connections) { }
        // Khi user join vào phòng của một chuyến đi
        public async Task JoinTripGroup(string tripId)
        {
            var membership = await RequireMembership(tripId);
            await Groups.AddToGroupAsync(Context.ConnectionId, membership.TripId);
            Connections.Join(nameof(LocationHub), Context.ConnectionId, membership.TripId, membership.User.UserId);
        }

        // Khi user leave khỏi phòng
        public async Task LeaveTripGroup(string tripId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, CanonicalTripId(tripId));
            Connections.Leave(nameof(LocationHub), Context.ConnectionId, CanonicalTripId(tripId));
        }

        // Nhận tọa độ mới từ 1 user và phát cho tất cả mọi người còn lại trong phòng
        public async Task UpdateLocation(string tripId, string userId, string userName, double latitude, double longitude)
        {
            // Gửi vị trí tới các người dùng khác trong group (trừ người gửi)
            var membership = await RequireMembership(tripId);
            if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180)
                throw new HubException("Tọa độ không hợp lệ.");
            await Clients.OthersInGroup(membership.TripId).SendAsync("ReceiveLocationUpdate",
                membership.User.UserId.ToString(), membership.User.Username, latitude, longitude);
        }
    }
}
