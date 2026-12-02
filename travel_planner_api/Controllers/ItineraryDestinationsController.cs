using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [Authorize]
    [ApiController]
    public class ItineraryDestinationsController : ControllerBase
    {
        private readonly IItineraryDestinationService _itineraryDestinationService;

        public ItineraryDestinationsController(IItineraryDestinationService itineraryDestinationService)
        {
            _itineraryDestinationService = itineraryDestinationService;
        }

        // GET: api/ItineraryDestinations
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ItineraryDestination>>> GetItineraryDestinations()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var destinations = await _itineraryDestinationService.GetItineraryDestinationsAsync(currentUserId);
            return Ok(destinations);
        }

        // GET: api/ItineraryDestinations/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ItineraryDestination>> GetItineraryDestination(int id)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var itineraryDestination = await _itineraryDestinationService.GetItineraryDestinationAsync(id, currentUserId);
            if (itineraryDestination == null) return NotFound();
            return Ok(itineraryDestination);
        }

        // PUT: api/ItineraryDestinations/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutItineraryDestination(int id, [FromBody] UpdateDestinationRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryDestinationService.PutItineraryDestinationAsync(id, request, currentUserId);
            return Ok(result);
        }

        // POST: api/ItineraryDestinations
        [HttpPost]
        public async Task<IActionResult> PostDestination([FromBody] CreateDestinationRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryDestinationService.PostDestinationAsync(request, currentUserId);
            return Ok(result);
        }

        // DELETE: api/ItineraryDestinations/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteItineraryDestination(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryDestinationService.DeleteItineraryDestinationAsync(id, currentUserId);
            return Ok(new { message = "Đã xóa địa điểm khỏi lịch trình thành công!" });
        }

        // GET: api/ItineraryDestinations/by-day/5
        [HttpGet("by-day/{dayId}")]
        public async Task<ActionResult<IEnumerable<ItineraryDestination>>> GetDestinationsByDay(int dayId)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var destinations = await _itineraryDestinationService.GetDestinationsByDayAsync(dayId, currentUserId);
            if (destinations == null)
            {
                return NotFound(new { message = "Chưa có địa điểm nào trong ngày này." });
            }
            return Ok(destinations);
        }
    }
}