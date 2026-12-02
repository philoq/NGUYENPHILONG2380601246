using System;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Services
{
    public interface IWeatherService
    {
        Task<object?> GetWeatherForecastAsync(decimal lat, decimal lon, DateTime targetDate);
    }
}
