using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class WeatherController : ControllerBase
    {
        private readonly IWeatherService _weatherService;

        public WeatherController(IWeatherService weatherService)
        {
            _weatherService = weatherService;
        }

        [HttpGet("forecast")]
        public async Task<IActionResult> GetForecast([FromQuery] decimal lat, [FromQuery] decimal lon, [FromQuery] DateTime date)
        {
            var weather = await _weatherService.GetWeatherForecastAsync(lat, lon, date);
            
            if (weather == null)
            {
                return BadRequest("Could not fetch weather data.");
            }

            return Ok(weather);
        }
    }
}
