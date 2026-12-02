using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface ILocationService
    {
        Task<IEnumerable<object>> SearchLocationsAsync(string query);
        Task<object?> ParseMapUrlAsync(ParseMapRequest req);
        Task<IEnumerable<Location>> GetLocationsAsync();
        Task<Location?> GetLocationAsync(int id);
    }
}
