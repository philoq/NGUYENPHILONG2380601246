using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Hubs
{
    [Microsoft.AspNetCore.Authorization.Authorize]
    public class ItineraryHub : AuthorizedTripHub
    {
        public ItineraryHub(TravelPlannerAPI.Models.TravelPlannerDbContext database, TripConnectionRegistry connections) : base(database, connections) { }
        // Join the itinerary group
        public async Task JoinItinerary(string itineraryId)
        {
            var membership = await RequireMembership(itineraryId);
            await Groups.AddToGroupAsync(Context.ConnectionId, membership.TripId);
            Connections.Join(nameof(ItineraryHub), Context.ConnectionId, membership.TripId, membership.User.UserId);
        }

        // Leave the itinerary group
        public async Task LeaveItinerary(string itineraryId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, CanonicalTripId(itineraryId));
            Connections.Leave(nameof(ItineraryHub), Context.ConnectionId, CanonicalTripId(itineraryId));
        }

        // Broadcast a chat message to all other members in the itinerary
        public async Task SendMessage(string itineraryId, string userId, string userName, string message, string timestamp)
        {
            var membership = await RequireMembership(itineraryId);
            if (string.IsNullOrWhiteSpace(message) || message.Length > 4000)
                throw new HubException("Tin nhắn phải có từ 1 đến 4000 ký tự.");
            await Clients.OthersInGroup(membership.TripId).SendAsync("ReceiveChatMessage", new {
                userId = membership.User.UserId, username = membership.User.Username,
                message, createdAt = DateTime.UtcNow
            });
        }

        // Notify others that the itinerary has been updated (e.g., location added/removed)
        public async Task NotifyItineraryUpdate(string itineraryId, string updateType, string details)
        {
            var membership = await RequireMembership(itineraryId);
            if (membership.Role != "Owner" && membership.Role != "Deputy" && membership.Role != "Admin")
                throw new HubException("Chỉ trưởng hoặc phó nhóm được thông báo cập nhật lịch trình.");
            await Clients.OthersInGroup(membership.TripId).SendAsync("ReceiveItineraryUpdate", updateType, details);
        }
        
        // Notify others about a new vote for an accommodation or location
        public async Task SendVote(string itineraryId, string itemId, string userId, string userName)
        {
            var membership = await RequireMembership(itineraryId);
            await Clients.OthersInGroup(membership.TripId).SendAsync("ReceiveVote", itemId,
                membership.User.UserId.ToString(), membership.User.Username);
        }
    }
}
