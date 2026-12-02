using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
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
    public class UsersController : ControllerBase
    {
        private readonly IUserService _userService;

        public UsersController(IUserService userService)
        {
            _userService = userService;
        }

        // GET: api/Users
        [HttpGet]
        public async Task<ActionResult<IEnumerable<PublicUserDto>>> GetUsers()
        {
            var users = await _userService.GetUsersAsync();
            return Ok(users);
        }

        // GET: api/Users/5
        [HttpGet("{id}")]
        public async Task<ActionResult<PublicUserDto>> GetUser(int id)
        {
            var user = await _userService.GetUserAsync(id);
            if (user == null) return NotFound();
            return Ok(user);
        }

        // GET: api/Users/by-username/{username}
        [HttpGet("by-username/{username}")]
        [AllowAnonymous]
        public async Task<IActionResult> GetUserByUsername(string username)
        {
            var user = await _userService.GetUserByUsernameAsync(username);
            if (user == null) return NotFound();
            return Ok(user);
        }

        // PUT: api/Users/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutUser(int id, UpdateProfileRequest request)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId))
                return Unauthorized();
            await _userService.PutUserAsync(id, request, currentUserId);
            return NoContent();
        }

        // API ĐĂNG KÝ
        [HttpPost("register")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("registration")]
        [AllowAnonymous]
        public async Task<IActionResult> Register([FromBody] RegisterUserRequest request)
        {
            await _userService.RegisterAsync(request);
            return Ok(new { message = "Đăng ký thành công!" });
        }

        // API ĐĂNG NHẬP VÀ SINH JWT TOKEN
        [HttpPost("login")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login([FromBody] LoginRequest loginUser)
        {
            var result = await _userService.LoginAsync(loginUser);
            return Ok(result);
        }

        // API LẤY THÔNG TIN CÁ NHÂN
        [HttpGet("profile")]
        [Authorize]
        public async Task<IActionResult> GetMyProfile()
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var profile = await _userService.GetMyProfileAsync(currentUserId);
            if (profile == null) return NotFound(new { message = "Không tìm thấy người dùng!" });

            return Ok(profile);
        }

        // API CẬP NHẬT THÔNG TIN CÁ NHÂN
        [HttpPut("profile")]
        [Authorize]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _userService.UpdateProfileAsync(currentUserId, request);
            return Ok(new { message = "Cập nhật thông tin thành công!" });
        }

        [HttpPost("upload-avatar")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("uploads")]
        [RequestSizeLimit(10 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
        [Authorize]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> UploadAvatar(IFormFile? imageFile)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            if (imageFile == null || imageFile.Length == 0) return BadRequest(new { message = "Vui lòng chọn ảnh." });
            if (Request.Form.Files.Count != 1) return BadRequest(new { message = "Chỉ nhận một ảnh đại diện mỗi lượt." });
            var avatarUrl = await _userService.UploadAvatarAsync(currentUserId, imageFile);
            return Ok(new { message = "Cập nhật ảnh đại diện thành công!", avatarUrl });
        }

        // API ĐỔI MẬT KHẨU
        [HttpPut("change-password")]
        [Authorize]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _userService.ChangePasswordAsync(currentUserId, request);
            return Ok(new { message = "Đổi mật khẩu thành công!" });
        }

        // DELETE: api/Users/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId))
                return Unauthorized();
            await _userService.DeleteUserAsync(id, currentUserId);
            return NoContent();
        }

        // API: LẤY THÔNG TIN TRANG CÁ NHÂN CỦA NGƯỜI KHÁC
        [HttpGet("{id}/profile")]
        public async Task<IActionResult> GetUserProfile(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = userIdString != null ? int.Parse(userIdString) : 0;

            var profile = await _userService.GetUserProfileAsync(id, currentUserId);
            if (profile == null)
                return NotFound(new { message = "Không tìm thấy người dùng." });

            return Ok(profile);
        }

        // API: TÌM KIẾM NGƯỜI DÙNG
        [HttpGet("search")]
        [Authorize]
        public async Task<IActionResult> SearchUsers([FromQuery] string q)
        {
            var currentUserIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = currentUserIdStr != null ? int.Parse(currentUserIdStr) : 0;

            var users = await _userService.SearchUsersAsync(q, currentUserId);
            return Ok(users);
        }

        // API: GỢI Ý NGƯỜI DÙNG (CHƯA FOLLOW)
        [HttpGet("suggested")]
        [Authorize]
        public async Task<IActionResult> GetSuggestedUsers()
        {
            var currentUserIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (currentUserIdStr == null) return Unauthorized();
            int currentUserId = int.Parse(currentUserIdStr);

            var suggestedUsers = await _userService.GetSuggestedUsersAsync(currentUserId);
            return Ok(suggestedUsers);
        }
    }
}
