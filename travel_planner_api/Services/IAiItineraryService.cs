using System.Threading.Tasks;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IAiItineraryService
    {
        Task<AiItineraryResponse?> GenerateItineraryAsync(AiItineraryRequest request);
        Task<object> SaveGeneratedItineraryAsync(AiSaveRequest request, int currentUserId);
    }
}
