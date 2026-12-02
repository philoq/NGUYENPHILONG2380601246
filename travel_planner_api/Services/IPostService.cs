using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services
{
    public interface IPostService
    {
        Task<IEnumerable<object>> GetFeedAsync(string sort, string filter, string search, int page, int pageSize, int currentUserId);
        Task<object?> GetPostAsync(int id, int currentUserId);
        Task<IEnumerable<object>> GetSavedPostsAsync(int currentUserId);
        Task<IEnumerable<object>> GetCommentsAsync(int postId, int page, int pageSize, int currentUserId);
        Task ProcessMentionsAsync(string content, int postId, User actor, string type);
    }
}
