using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Hubs
{
    [Microsoft.AspNetCore.Authorization.Authorize]
    public class PostHub : Hub
    {
        private readonly TravelPlannerAPI.Models.TravelPlannerDbContext _database;
        public PostHub(TravelPlannerAPI.Models.TravelPlannerDbContext database) => _database = database;
        public async Task JoinPostGroup(string postId)
        {
            if (!int.TryParse(postId, out var id) || id <= 0 || await _database.Posts.FindAsync(id) == null)
                throw new HubException("Không tìm thấy bài viết.");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"Post_{id}");
        }

        public async Task LeavePostGroup(string postId)
        {
            if (!int.TryParse(postId, out var id) || id <= 0) throw new HubException("Mã bài viết không hợp lệ.");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Post_{id}");
        }
    }
}
