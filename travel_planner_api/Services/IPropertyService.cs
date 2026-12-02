using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IPropertyService
    {
        Task<IEnumerable<Property>> GetPropertiesAsync(string? search, decimal? maxPrice, int? guests, int? rooms, DateTime? checkIn, DateTime? checkOut);
        Task<Property?> GetPropertyAsync(int id);
        Task<Property> CreatePropertyAsync(CreatePropertyDto dto, int hostId);
        Task UpdatePropertyAsync(int id, UpdatePropertyDto dto, int hostId);
        Task<bool> TogglePropertyStatusAsync(int id, int hostId);
        Task<IEnumerable<Property>> GetHostPropertiesAsync(int hostId);
    }
}
