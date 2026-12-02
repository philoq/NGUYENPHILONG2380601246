using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class AiItineraryController : ControllerBase
    {
        private readonly IAiItineraryService _aiItineraryService;
        private readonly AiCandidateChangeService? _changes;

        public AiItineraryController(IAiItineraryService aiItineraryService,AiCandidateChangeService? changes=null)
        {
            _aiItineraryService = aiItineraryService;
            _changes=changes;
        }

        [HttpPost("candidate-preview")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("candidate-changes")]
        [RequestSizeLimit(1024*1024)]
        public async Task<IActionResult> CandidatePreview([FromBody] AiCandidateChangeRequest request)
        {
            if(!int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,out var userId))return Unauthorized();
            return Ok(await (_changes??throw new InvalidOperationException("Chưa cấu hình xem trước địa điểm.")).Preview(request,userId));
        }
        [HttpPost("candidate-apply")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("candidate-changes")]
        [RequestSizeLimit(1024*1024)]
        public async Task<IActionResult> CandidateApply([FromBody] AiCandidateApplyRequest request)
        {
            if(!int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,out var userId))return Unauthorized();
            return Ok(await (_changes??throw new InvalidOperationException("Chưa cấu hình áp dụng địa điểm.")).Apply(request,userId));
        }

        [HttpPost("generate")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("ai-generation")]
        public async Task<IActionResult> GenerateItinerary([FromBody] AiItineraryRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Destination) || request.Destination.Length > 200 ||
                request.NumberOfDays <= 0 || request.NumberOfDays > 30 || request.NumberOfPeople <= 0 ||
                request.Budget < 0 || (request.Preferences?.Length ?? 0) > 2000)
            {
                return BadRequest("Invalid request. Destination and NumberOfDays are required.");
            }

            if (!TripProvinces.IsValid(request.ProvinceCode))
                return BadRequest(new { message = "Vui lòng chọn tỉnh/thành phố hợp lệ." });

            var response = await _aiItineraryService.GenerateItineraryAsync(request);
            if (response == null)
            {
                return StatusCode(500, "Failed to generate itinerary.");
            }

            return Ok(response);
        }

        [HttpPost("save")]
        public async Task<IActionResult> SaveGeneratedItinerary([FromBody] AiSaveRequest request)
        {
            if (request == null || request.GeneratedData == null)
                return BadRequest("Invalid data");

            if (!int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var currentUserId))
                return Unauthorized();
            var result = await _aiItineraryService.SaveGeneratedItineraryAsync(request, currentUserId);
            return Ok(result);
        }
    }
}
