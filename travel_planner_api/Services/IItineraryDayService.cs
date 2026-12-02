using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IItineraryDayService
    {
        Task<IEnumerable<ItineraryDay>> GetItineraryDaysAsync(int currentUserId);
        Task<ItineraryDay?> GetItineraryDayAsync(int id, int currentUserId);
        Task<IEnumerable<ItineraryDay>?> GetDaysByItineraryAsync(int itineraryId, int currentUserId);
        Task<object> PostItineraryDayAsync(CreateDayRequest request, int currentUserId);
        Task<object> GenerateDaysAsync(GenerateDaysRequest request, int currentUserId);
        Task<object> PutItineraryDayAsync(int id, UpdateDayRequest request, int currentUserId);
        Task DeleteItineraryDayAsync(int id, int currentUserId);
    }
}
