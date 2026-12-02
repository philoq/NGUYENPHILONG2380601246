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
    public class ItineraryMembersController : ControllerBase
    {
        private readonly IItineraryMemberService _itineraryMemberService;
        private readonly IItineraryService _itineraryService;

        public ItineraryMembersController(IItineraryMemberService itineraryMemberService, IItineraryService itineraryService)
        {
            _itineraryMemberService = itineraryMemberService;
            _itineraryService = itineraryService;
        }

        // GET: api/ItineraryMembers
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ItineraryMember>>> GetItineraryMembers()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var members = await _itineraryMemberService.GetItineraryMembersAsync(currentUserId);
            return Ok(members);
        }

        // GET: api/ItineraryMembers/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ItineraryMember>> GetItineraryMember(int id)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var itineraryMember = await _itineraryMemberService.GetItineraryMemberAsync(id, currentUserId);
            if (itineraryMember == null) return NotFound();
            return Ok(itineraryMember);
        }

        // LẤY DANH SÁCH THÀNH VIÊN CỦA MỘT CHUYẾN ĐI
        [HttpGet("by-itinerary/{itineraryId}")]
        public async Task<IActionResult> GetMembersByItinerary(int itineraryId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            
            if (!await _itineraryService.HasAccessAsync(itineraryId, int.Parse(userIdString))) return Forbid();

            var membersList = await _itineraryMemberService.GetMembersByItineraryAsync(itineraryId, int.Parse(userIdString));
            return Ok(membersList);
        }

        // API GỬI LỜI MỜI THAM GIA
        [HttpPost("invite")]
        public async Task<IActionResult> InviteMember([FromBody] InviteRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var currentUsername = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;

            await _itineraryMemberService.InviteMemberAsync(request, currentUserId, currentUsername);
            return Ok(new { message = "Đã gửi lời mời thành công!" });
        }

        // API XÁC NHẬN LỜI MỜI
        [HttpPut("accept/{itineraryId}")]
        public async Task<IActionResult> AcceptInvite(int itineraryId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _itineraryMemberService.AcceptInviteAsync(itineraryId, currentUserId);
            return Ok(new { message = "Đã tham gia chuyến đi thành công!" });
        }

        [HttpPut("decline/{itineraryId}")]
        public async Task<IActionResult> DeclineInvite(int itineraryId)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId))
                return Unauthorized();

            await _itineraryMemberService.DeclineInviteAsync(itineraryId, currentUserId);
            return Ok(new { message = "Đã từ chối lời mời tham gia chuyến đi." });
        }

        // API LẤY DANH SÁCH LỜI MỜI ĐANG CHỜ
        [HttpGet("my-invitations")]
        public async Task<IActionResult> GetMyInvitations()
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var invitations = await _itineraryMemberService.GetMyInvitationsAsync(currentUserId);
            return Ok(invitations);
        }

        // ĐUỔI THÀNH VIÊN
        [HttpDelete("kick/{itineraryId}/{targetUserId}")]
        public async Task<IActionResult> KickMember(int itineraryId, int targetUserId)
        {
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

            await _itineraryMemberService.KickMemberAsync(itineraryId, targetUserId, currentUserId);
            return Ok(new { message = "Đã gỡ thành viên khỏi chuyến đi!" });
        }

        // THĂNG CHỨC LÊN PHÓ NHÓM
        [HttpPut("promote/{itineraryId}/{targetUserId}")]
        public async Task<IActionResult> PromoteToDeputy(int itineraryId, int targetUserId)
        {
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

            await _itineraryMemberService.PromoteToDeputyAsync(itineraryId, targetUserId, currentUserId);
            return Ok(new { message = "Đã thăng chức thành Phó nhóm!" });
        }

        // GIÁNG CHỨC XUỐNG MEMBER
        [HttpPut("demote/{itineraryId}/{targetUserId}")]
        public async Task<IActionResult> DemoteToMember(int itineraryId, int targetUserId)
        {
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

            await _itineraryMemberService.DemoteToMemberAsync(itineraryId, targetUserId, currentUserId);
            return Ok(new { message = "Đã giáng chức xuống Thành viên!" });
        }
    }
}
