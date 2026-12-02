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
    [ApiController]
    [Authorize]
    public class ItineraryDaysController : ControllerBase
    {
        private readonly IItineraryDayService _itineraryDayService;
        private readonly IItineraryService _itineraryService;

        public ItineraryDaysController(IItineraryDayService itineraryDayService, IItineraryService itineraryService)
        {
            _itineraryDayService = itineraryDayService;
            _itineraryService = itineraryService;
        }

        // GET: api/ItineraryDays
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ItineraryDay>>> GetItineraryDays()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var days = await _itineraryDayService.GetItineraryDaysAsync(currentUserId);
            return Ok(days);
        }

        // GET: api/ItineraryDays/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ItineraryDay>> GetItineraryDay(int id)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var itineraryDay = await _itineraryDayService.GetItineraryDayAsync(id, currentUserId);
            if (itineraryDay == null) return NotFound();
            return Ok(itineraryDay);
        }

        // GET: api/ItineraryDays/by-itinerary/5
        [HttpGet("by-itinerary/{itineraryId}")]
        public async Task<ActionResult<IEnumerable<ItineraryDay>>> GetDaysByItinerary(int itineraryId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            
            if (!await _itineraryService.HasAccessAsync(itineraryId, int.Parse(userIdString))) return Forbid();

            var days = await _itineraryDayService.GetDaysByItineraryAsync(itineraryId, int.Parse(userIdString));
            if (days == null)
            {
                return NotFound(new { message = "Chưa có ngày lịch trình nào được tạo cho chuyến đi này." });
            }
            return Ok(days);
        }

        [HttpPost]
        public async Task<IActionResult> PostItineraryDay([FromBody] CreateDayRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryDayService.PostItineraryDayAsync(request, currentUserId);
            return Ok(result);
        }

        [HttpPost("generate")]
        public async Task<IActionResult> GenerateDays([FromBody] GenerateDaysRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryDayService.GenerateDaysAsync(request, currentUserId);
            return Ok(result);
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> PutItineraryDay(int id, [FromBody] UpdateDayRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryDayService.PutItineraryDayAsync(id, request, currentUserId);
            return Ok(result);
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteItineraryDay(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryDayService.DeleteItineraryDayAsync(id, currentUserId);
            return NoContent();
        }
    }
}