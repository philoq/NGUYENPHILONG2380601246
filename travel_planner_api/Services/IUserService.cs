using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IUserService
    {
        Task<IEnumerable<PublicUserDto>> GetUsersAsync();
        Task<PublicUserDto?> GetUserAsync(int id);
        Task<object?> GetUserByUsernameAsync(string username);
        Task PutUserAsync(int id, UpdateProfileRequest request, int currentUserId);
        Task RegisterAsync(RegisterUserRequest request);
        Task<object> LoginAsync(LoginRequest loginUser);
        Task<object?> GetMyProfileAsync(int currentUserId);
        Task UpdateProfileAsync(int currentUserId, UpdateProfileRequest request);
        Task<string> UploadAvatarAsync(int currentUserId, IFormFile imageFile);
        Task ChangePasswordAsync(int currentUserId, ChangePasswordRequest request);
        Task DeleteUserAsync(int id, int currentUserId);
        
        Task<object?> GetUserProfileAsync(int targetId, int currentUserId);
        Task<IEnumerable<object>> SearchUsersAsync(string q, int currentUserId);
        Task<IEnumerable<object>> GetSuggestedUsersAsync(int currentUserId);
    }
}
