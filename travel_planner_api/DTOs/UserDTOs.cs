using System.ComponentModel.DataAnnotations;

namespace TravelPlannerAPI.DTOs
{
    public class RegisterUserRequest
    {
        [Required, RegularExpression(@"^[a-zA-Z0-9._]{1,30}$")]
        public string Username { get; set; } = null!;
        [Required, EmailAddress, StringLength(100)]
        public string Email { get; set; } = null!;
        // Keep the existing wire name; this is the plaintext password from the client.
        [Required, StringLength(128, MinimumLength = 8)]
        public string PasswordHash { get; set; } = null!;
        public bool IsHost { get; set; }
    }

    public class PublicUserDto
    {
        public int UserId { get; set; }
        public string Username { get; set; } = null!;
        public string? FullName { get; set; }
        public string? AvatarUrl { get; set; }
        public string? Bio { get; set; }
        public string? Gender { get; set; }
        public DateTime? CreatedAt { get; set; }
        public bool IsHost { get; set; }
    }
    public class LoginRequest
    {
        public string Username { get; set; } = null!;
        public string PasswordHash { get; set; } = null!;
    }

    public class UpdateProfileRequest
    {
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? Bio { get; set; }
        public string? Username { get; set; }
        public string? Gender { get; set; }
    }

    public class ChangePasswordRequest
    {
        [Required]
        public string OldPassword { get; set; } = null!;
        [Required, StringLength(128, MinimumLength = 8)]
        public string NewPassword { get; set; } = null!;
    }
}
