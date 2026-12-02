using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services
{
    public interface INotificationService
    {
        Task<IEnumerable<Notification>> GetMyNotificationsAsync(int userId);
        Task MarkAsReadAsync(int id, int userId);
        Task MarkAllAsReadAsync(int userId);
    }
}
