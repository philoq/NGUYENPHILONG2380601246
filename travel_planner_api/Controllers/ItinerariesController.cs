using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class ItinerariesController : ControllerBase
    {
        private readonly TravelPlannerDbContext _context;
        private readonly IItineraryService _itineraryService;

        public ItinerariesController(TravelPlannerDbContext context, IItineraryService itineraryService)
        {
            _context = context;
            _itineraryService = itineraryService;
        }

        // GET: api/Itineraries
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Itinerary>>> GetItineraries([FromQuery] bool isTemplate = false)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var myItineraries = await _context.Itineraries
                .Include(i => i.ItineraryMembers)
                .Where(i => (i.OwnerId == currentUserId || i.ItineraryMembers.Any(m => m.UserId == currentUserId && m.Status == "Accepted")) && i.IsTemplate == isTemplate)
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();

            return myItineraries;
        }

        [HttpGet("my-itineraries")]
        public async Task<ActionResult<IEnumerable<Itinerary>>> GetMyItineraries()
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int userId = int.Parse(userIdString);

            var myTrips = await _context.Itineraries
                .Include(i => i.ItineraryMembers)
                .Where(i => i.OwnerId == userId || i.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted"))
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();

            return myTrips;
        }

        [HttpGet("booking-options")]
        public async Task<IActionResult> GetBookingOptions()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
            var options = await _context.Itineraries.AsNoTracking()
                .Where(i => i.OwnerId == userId)
                .Select(i => new
                {
                    i.ItineraryId, i.Title, i.ProvinceCode,
                    CheckIn = i.ItineraryDays.Min(d => d.Date),
                    CheckOut = i.ItineraryDays.Max(d => d.Date)
                })
                .Where(i => i.CheckIn < i.CheckOut)
                .OrderByDescending(i => i.CheckIn).ThenBy(i => i.ItineraryId)
                .ToListAsync();
            return Ok(options);
        }

        // GET: api/Itineraries/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Itinerary>> GetItinerary(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            
            if (!await HasAccess(id, int.Parse(userIdString))) return Forbid();

            var itinerary = await _context.Itineraries.FindAsync(id);
            if (itinerary == null) return NotFound();
            if (!await _context.Itineraries.Participating(int.Parse(userIdString)).AnyAsync(i => i.ItineraryId == id))
                return Ok(new { itinerary.ItineraryId, itinerary.Title, itinerary.OwnerId,
                    itinerary.StartDate, itinerary.EndDate, itinerary.IsPublic, itinerary.IsTemplate,
                    itinerary.ImageUrl, itinerary.CreatedAt, totalFund = (decimal?)null });
            return itinerary;
        }

        // Chi tiết chuyến đi kèm tọa độ bản đồ.
        [HttpGet("full/{id}")]
        public async Task<IActionResult> GetFullItinerary(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryService.GetFullItineraryAsync(id, currentUserId);
            if (result == null)
                return NotFound(new { message = "Không tìm thấy thông tin chuyến đi này." });
            return Ok(result);
        }

        // SỬA THÔNG TIN CHUYẾN ĐI
        [HttpPut("{id}")]
        public async Task<IActionResult> PutItinerary(int id, RenameItineraryRequest request)
        {
            if (request.ItineraryId.HasValue && id != request.ItineraryId.Value)
            {
                return BadRequest();
            }

            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();

            var existingItinerary = await _context.Itineraries.FindAsync(id);
            if (existingItinerary == null) return NotFound();

            if (existingItinerary.OwnerId != currentUserId)
            {
                return StatusCode(403, new { message = "Chỉ trưởng nhóm mới được phép đổi tên chuyến đi!" });
            }

            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 255)
                return BadRequest(new { message = "Tên chuyến đi phải có từ 1 đến 255 ký tự." });
            if (request.ProvinceCode != null && !TripProvinces.IsValid(request.ProvinceCode))
                return BadRequest(new { message = "Tỉnh/thành phố không hợp lệ." });
            existingItinerary.Title = request.Title.Trim();
            if (request.ProvinceCode != null) existingItinerary.ProvinceCode = request.ProvinceCode;

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // POST: api/Itineraries
        [HttpPost]
        public async Task<ActionResult<Itinerary>> PostItinerary(CreateItineraryRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();

            int currentUserId = int.Parse(userIdString);
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 255)
                return BadRequest(new { message = "Tên chuyến đi phải có từ 1 đến 255 ký tự." });
            if (!TripProvinces.IsValid(request.ProvinceCode))
                return BadRequest(new { message = "Vui lòng chọn tỉnh/thành phố hợp lệ." });
            var itinerary = new Itinerary { Title = request.Title.Trim(), ProvinceCode = request.ProvinceCode, OwnerId = currentUserId, IsPublic = false };

            var ownerMember = new ItineraryMember
            {
                Itinerary = itinerary,
                UserId = currentUserId,
                Role = "Owner",
                Status = "Accepted",
                JoinedAt = DateTime.UtcNow
            };

            _context.Itineraries.Add(itinerary);
            _context.ItineraryMembers.Add(ownerMember);
            await _context.SaveChangesAsync();

            return CreatedAtAction("GetItinerary", new { id = itinerary.ItineraryId }, itinerary);
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteItinerary(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryService.DeleteItineraryAsync(id, currentUserId);
            return Ok(new { message = "Đã xóa chuyến đi và g�?đính kèm khỏi các bài viết!" });
        }

                private async Task<bool> HasAccess(int itineraryId, int userId)
        {
            var itinerary = await _context.Itineraries.Include(i => i.ItineraryMembers).FirstOrDefaultAsync(i => i.ItineraryId == itineraryId);
            if (itinerary == null) return false;
            if (itinerary.IsPublic == true || itinerary.OwnerId == userId) return true;
            return itinerary.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted");
        }

        private bool ItineraryExists(int id)
        {
            return _context.Itineraries.Any(e => e.ItineraryId == id);
        }

        // API: NẠP THÊM QU�?CHO CHUYẾN ĐI
        [HttpPut("{id}/add-fund")]
        public async Task<IActionResult> AddFund(int id, [FromBody] AddFundRequest request)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            // Public visibility and pending invitations never grant financial access.
            if (!await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == id)) return Forbid();
            if (request.Amount <= 0 || request.Amount > AddFundRequest.MaximumAmount || decimal.Round(request.Amount, 2) != request.Amount)
                return BadRequest(new { message = "Số tiền phải lớn hơn 0, không quá 1 tỷ đồng và có tối đa 2 chữ số thập phân." });
            var itinerary = await _context.Itineraries.FindAsync(id);
            if (itinerary == null) return NotFound(new { message = "Không tìm thấy chuyến đi" });
            if (itinerary.TotalFund > 9_999_999_999_999_999.99m - request.Amount)
                return BadRequest(new { message = "Tổng quỹ vượt giới hạn lưu trữ." });
            itinerary.TotalFund += request.Amount;

            await _context.SaveChangesAsync();
            return Ok(new { message = "Đã nạp quỹ thành công!", newTotal = itinerary.TotalFund });
        }

        //LẤY DANH SÁCH TIN NHẮN TRONG NHÓM
        [HttpGet("{id}/chat")]
        public async Task<IActionResult> GetChatMessages(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            
            var userId = int.Parse(userIdString);
            if (!await _context.Itineraries.AnyAsync(i => i.ItineraryId == id &&
                (i.OwnerId == userId || i.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted"))))
                return Forbid();

            var messages = await _context.ChatMessages
                .Where(m => m.ItineraryId == id)
                .Include(m => m.User)
                .OrderBy(m => m.CreatedAt) 
                .Select(m => new {
                    id = m.Id,
                    userId = m.UserId,
                    username = m.User != null ? m.User.Username : "AI Assistant",
                    message = m.Message,
                    createdAt = m.CreatedAt
                })
                .ToListAsync();

            return Ok(messages);
        }

        // GỬI TIN NHẮN MỚI
        [HttpPost("{id}/chat")]
        public async Task<IActionResult> SendMessage(int id, [FromBody] ChatRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryService.SendMessageAsync(id, request, currentUserId);
            return Ok(new { message = "Đã gửi tin nhắn!" });
        }

        // LƯU BẢN SAO CHUYẾN ĐI (DEEP COPY)
        [HttpPost("{id}/clone")]
        public async Task<IActionResult> CloneItinerary(int id, [FromBody] CloneRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var result = await _itineraryService.CloneItineraryAsync(id, request, currentUserId);
            return Ok(result);
        }

        [HttpPost("{templateId}/finalize")]
        public async Task<IActionResult> FinalizeTrip(int templateId, [FromBody] FinalizeRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryService.FinalizeTripAsync(templateId, request, currentUserId);
            return Ok(new { message = "Đã thêm vào Tour của bạn!" });
        }

        // POST: api/Itineraries/{id}/optimize
        [HttpPost("{id}/optimize")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("ai-generation")]
        public async Task<IActionResult> OptimizeItinerary(int id, [FromQuery] decimal lat = 16.0594m, [FromQuery] decimal lon = 108.2166m)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();

            if (!await HasAccess(id, int.Parse(userIdString))) return Forbid();

            var result = await _itineraryService.OptimizeItineraryAsync(id, lat, lon);
            
            if (result != null && result.GetType().GetProperty("isAlreadyOptimized") != null)
            {
                return Ok(result);
            }

            return Content(result as string ?? "", "application/json");
        }

        [HttpPost("{id}/apply-optimized")]
        public async Task<IActionResult> ApplyOptimized(int id, [FromBody] ApplyOptimizedRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryService.ApplyOptimizedAsync(id, request, currentUserId);
            return Ok(new { message = "Đã áp dụng lịch trình mới!" });
        }
    }
}

