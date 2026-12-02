using TravelPlannerAPI.Constants;
using TravelPlannerAPI.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using TravelPlannerAPI.Helpers;
using System.IO;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services
{
    public class UserService : IUserService
    {
        private readonly TravelPlannerDbContext _context;

        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;
        public UserService(TravelPlannerDbContext context, IConfiguration configuration, IWebHostEnvironment environment)
        {
            _context = context;
            _configuration = configuration;
            _environment = environment;
        }

        
        private static readonly System.Linq.Expressions.Expression<Func<User, PublicUserDto>> PublicUserProjection = u => new PublicUserDto
        {
            UserId = u.UserId, Username = u.Username, FullName = u.FullName,
            AvatarUrl = u.AvatarUrl, Bio = u.Bio, Gender = u.Gender,
            CreatedAt = u.CreatedAt, IsHost = u.IsHost
        };

        public async Task<IEnumerable<PublicUserDto>> GetUsersAsync() =>
            await _context.Users.AsNoTracking().Select(PublicUserProjection).ToListAsync();

        public async Task<PublicUserDto?> GetUserAsync(int id) =>
            await _context.Users.AsNoTracking().Where(u => u.UserId == id).Select(PublicUserProjection).FirstOrDefaultAsync();

        public async Task<object?> GetUserByUsernameAsync(string username)
        {
            var user = await _context.Users.SingleOrDefaultAsync(u => u.Username == username);
            if (user == null) return null;
            return new { userId = user.UserId, username = user.Username, avatarUrl = user.AvatarUrl };
        }

        public async Task PutUserAsync(int id, UpdateProfileRequest request, int currentUserId)
        {
            if (id != currentUserId) throw new UnauthorizedAccessException("Không được sửa tài khoản của người khác.");
            await UpdateProfileAsync(currentUserId, request);
        }

        public async Task RegisterAsync(RegisterUserRequest request)
        {
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request,
                new System.ComponentModel.DataAnnotations.ValidationContext(request), true);
            var userExists = await _context.Users.AnyAsync(u => u.Username == request.Username);
            if (userExists) throw new InvalidOperationException(AppConstants.ErrorMessages.UsernameAlreadyExists);
            if (await _context.Users.AnyAsync(u => u.Email == request.Email))
                throw new InvalidOperationException("Email đã được sử dụng.");
            var user = new User
            {
                Username = request.Username, Email = request.Email,
                PasswordHash = SecurityHelper.HashPassword(request.PasswordHash),
                IsHost = request.IsHost, CreatedAt = DateTime.UtcNow
            };
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
        }

        public async Task<object> LoginAsync(LoginRequest loginUser)
        {
            if (string.IsNullOrEmpty(loginUser.Username) || string.IsNullOrEmpty(loginUser.PasswordHash))
                throw new ArgumentException(AppConstants.ErrorMessages.MissingCredentials);

            var user = await _context.Users.SingleOrDefaultAsync(u => u.Username == loginUser.Username);
            if (user == null) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.WrongUsername);

            if (!SecurityHelper.VerifyPassword(loginUser.PasswordHash, user.PasswordHash))
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.WrongPassword);
            if (SecurityHelper.IsLegacyHash(user.PasswordHash))
            {
                user.PasswordHash = SecurityHelper.HashPassword(loginUser.PasswordHash);
                await _context.SaveChangesAsync();
            }

            var tokenHandler = new JwtSecurityTokenHandler();
            var secretKey = _configuration["Jwt:Key"] ?? "MotChuoiBaoMatCucKyDaiVaPhucTapChoTravelApp123!@#";
            var key = Encoding.ASCII.GetBytes(secretKey);

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                    new Claim(ClaimTypes.Name, user.Username)
                }),
                Expires = DateTime.UtcNow.AddDays(7),
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            var token = tokenHandler.CreateToken(tokenDescriptor);
            var tokenString = tokenHandler.WriteToken(token);

            return new { message = "Thành công", token = tokenString, id = user.UserId, isHost = user.IsHost };
        }

        public async Task<object?> GetMyProfileAsync(int currentUserId)
        {
            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) return null;

            return new
            {
                userId = user.UserId,
                username = user.Username,
                fullName = user.FullName ?? "",
                email = user.Email ?? "",
                bio = user.Bio ?? "",
                gender = user.Gender ?? "",
                avatarUrl = user.AvatarUrl ?? "",
                isHost = user.IsHost
            };
        }

        public async Task UpdateProfileAsync(int currentUserId, UpdateProfileRequest request)
        {
            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) throw new KeyNotFoundException();

            if (request.Username != null && request.Username != user.Username)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(request.Username, @"^[a-zA-Z0-9._]{1,30}$"))
                {
                    throw new ArgumentException(AppConstants.ErrorMessages.InvalidUsernameFormat);
                }
                var exists = await _context.Users.AnyAsync(u => u.Username == request.Username);
                if (exists) throw new InvalidOperationException(AppConstants.ErrorMessages.UsernameAlreadyInUse);
                user.Username = request.Username;
            }

            if (request.FullName != null) user.FullName = request.FullName;
            if (request.Email != null) user.Email = request.Email;
            if (request.Bio != null) user.Bio = request.Bio;
            if (request.Gender != null) user.Gender = request.Gender;

            _context.Entry(user).State = EntityState.Modified;
            await _context.SaveChangesAsync();
        }

        public async Task<string> UploadAvatarAsync(int currentUserId, IFormFile imageFile)
        {
            if (imageFile == null || imageFile.Length == 0) throw new ArgumentException(AppConstants.ErrorMessages.NoImageFile);

            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) throw new KeyNotFoundException();

            var root = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            await using var images = await SafeImageUpload.Prepare(new[] { imageFile }, 1);
            var urls = await images.Write(root, "avatars");
            var oldUrl = user.AvatarUrl;
            user.AvatarUrl = urls[0];
            _context.Entry(user).State = EntityState.Modified;
            await _context.SaveChangesAsync();
            images.Confirm();
            SafeImageUpload.DeleteOwned(root, "avatars", oldUrl);
            return user.AvatarUrl;
        }

        public async Task ChangePasswordAsync(int currentUserId, ChangePasswordRequest request)
        {
            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) throw new KeyNotFoundException();

            if (!SecurityHelper.VerifyPassword(request.OldPassword, user.PasswordHash))
            {
                throw new ArgumentException(AppConstants.ErrorMessages.IncorrectOldPassword);
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8 || request.NewPassword.Length > 128)
                throw new ArgumentException("Mật khẩu mới phải có từ 8 đến 128 ký tự.");
            user.PasswordHash = SecurityHelper.HashPassword(request.NewPassword);

            _context.Entry(user).State = EntityState.Modified;
            await _context.SaveChangesAsync();
        }

        public async Task DeleteUserAsync(int id, int currentUserId)
        {
            if (id != currentUserId) throw new UnauthorizedAccessException("Không được xóa tài khoản của người khác.");
            var user = await _context.Users.FindAsync(id);
            if (user == null) throw new KeyNotFoundException();

            _context.Users.Remove(user);
            await _context.SaveChangesAsync();
        }

        public async Task<object?> GetUserProfileAsync(int targetId, int currentUserId)
        {
            var targetUser = await _context.Users.FindAsync(targetId);
            if (targetUser == null)
                return null;

            var followerCount = await _context.Follows.CountAsync(f => f.FollowingId == targetId);
            var followingCount = await _context.Follows.CountAsync(f => f.FollowerId == targetId);

            var isFollowing = await _context.Follows.AnyAsync(f => f.FollowerId == currentUserId && f.FollowingId == targetId);

            var posts = await _context.Posts
                .Where(p => p.UserId == targetId)
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => new {
                    postId = p.PostId,
                    content = p.Content,
                    createdAt = p.CreatedAt,
                    authorId = p.UserId,
                    authorName = p.User.Username,
                    authorAvatarUrl = p.User.AvatarUrl,
                    imageUrl = p.ImageUrl,
                    images = p.PostImages.Select(img => img.ImageUrl).ToList(),
                    locationName = p.Location != null ? p.Location.Name : null,
                    isItineraryDeleted = p.IsItineraryDeleted,
                    itinerarySnapshot = p.Itinerary == null ? null : new
                    {
                        itineraryId = p.Itinerary.ItineraryId,
                        title = p.Itinerary.Title,
                        totalDays = p.Itinerary.ItineraryDays.Count(),
                        memberCount = p.Itinerary.ItineraryMembers.Count(),
                        totalSpent = p.Itinerary.Expenses.Sum(e => e.Amount)
                    },
                    likeCount = p.PostLikes.Count(),
                    commentCount = p.PostComments.Count(),
                    isLikedByMe = p.PostLikes.Any(l => l.UserId == currentUserId),
                    isSavedByMe = _context.SavedPosts.Any(s => s.PostId == p.PostId && s.UserId == currentUserId)
                })
                .ToListAsync();

            return new
            {
                userId = targetUser.UserId,
                username = targetUser.Username,
                email = targetUser.Email ?? "",
                fullName = targetUser.FullName ?? "",
                bio = targetUser.Bio ?? "",
                gender = targetUser.Gender ?? "",
                avatarUrl = targetUser.AvatarUrl ?? "",
                followerCount = followerCount,
                followingCount = followingCount,
                isFollowing = isFollowing,
                postCount = posts.Count,
                posts = posts
            };
        }

        public async Task<IEnumerable<object>> SearchUsersAsync(string q, int currentUserId)
        {
            if (string.IsNullOrWhiteSpace(q)) return new List<object>();

            return await _context.Users
                .Where(u => u.UserId != currentUserId && (u.Username.Contains(q) || (u.FullName != null && u.FullName.Contains(q)) || u.UserId.ToString() == q))
                .Take(5)
                .Select(u => new {
                    userId = u.UserId,
                    username = u.Username,
                    fullName = u.FullName ?? "",
                    avatarUrl = u.AvatarUrl ?? ""
                })
                .ToListAsync();
        }

        public async Task<IEnumerable<object>> GetSuggestedUsersAsync(int currentUserId)
        {
            var followingIds = await _context.Follows
                .Where(f => f.FollowerId == currentUserId)
                .Select(f => f.FollowingId)
                .ToListAsync();

            return await _context.Users
                .Where(u => u.UserId != currentUserId && !followingIds.Contains(u.UserId))
                .OrderByDescending(u => u.FollowFollowings.Count)
                .Take(5)
                .Select(u => new {
                    userId = u.UserId,
                    username = u.Username,
                    fullName = u.FullName ?? "",
                    avatarUrl = u.AvatarUrl ?? "",
                    followerCount = u.FollowFollowings.Count
                })
                .ToListAsync();
        }
    }
}
