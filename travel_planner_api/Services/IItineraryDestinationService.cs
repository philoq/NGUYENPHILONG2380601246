using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IItineraryDestinationService
    {
        Task<IEnumerable<ItineraryDestination>> GetItineraryDestinationsAsync(int currentUserId);
        Task<ItineraryDestination?> GetItineraryDestinationAsync(int id, int currentUserId);
        Task<IEnumerable<ItineraryDestination>?> GetDestinationsByDayAsync(int dayId, int currentUserId);
        Task<ActivityMutationResult> PutItineraryDestinationAsync(int id, UpdateDestinationRequest request, int currentUserId);
        Task<ActivityMutationResult> PostDestinationAsync(CreateDestinationRequest request, int currentUserId);
        Task DeleteItineraryDestinationAsync(int id, int currentUserId);
    }
}
