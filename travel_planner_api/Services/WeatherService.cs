using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Services
{
    public class WeatherService : IWeatherService
    {
        private readonly HttpClient _httpClient;

        public WeatherService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<object?> GetWeatherForecastAsync(decimal lat, decimal lon, DateTime targetDate)
        {
            // Note: OpenWeatherMap free tier forecast is up to 5 days / 3 hours.
            // For dates far in the future, usually a different API or historical data is needed.
            // This is a mock/placeholder implementation.
            
            try
            {
                // In real app, call: $"https://api.openweathermap.org/data/2.5/forecast?lat={lat}&lon={lon}&appid={_apiKey}&units=metric"
                // var response = await _httpClient.GetAsync(url);
                // var json = await response.Content.ReadAsStringAsync();
                // return JsonSerializer.Deserialize<object>(json);
                
                // Return mock data for demonstration
                return new 
                {
                    Temperature = 25.5,
                    Condition = "Sunny",
                    IconUrl = "https://openweathermap.org/img/wn/01d@2x.png",
                    TargetDate = targetDate
                };
            }
            catch (Exception)
            {
                // Log exception
                return null;
            }
        }
    }
}
