const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_api\\Controllers\\UsersController.cs';
let content = fs.readFileSync(file, 'utf8');

// Add IWebHostEnvironment
content = content.replace(
    'private readonly IConfiguration _configuration;',
    'private readonly IConfiguration _configuration;\n        private readonly IWebHostEnvironment _environment;'
);
content = content.replace(
    'public UsersController(TravelSocialDbContext context, IConfiguration configuration)',
    'public UsersController(TravelSocialDbContext context, IConfiguration configuration, IWebHostEnvironment environment)'
);
content = content.replace(
    '_configuration = configuration;',
    '_configuration = configuration;\n            _environment = environment;'
);

// GetMyProfile
content = content.replace(
    `                bio = user.Bio ?? ""\n            });`,
    `                bio = user.Bio ?? "",\n                gender = user.Gender ?? "",\n                avatarUrl = user.AvatarUrl ?? ""\n            });`
);

// GetUserProfile
content = content.replace(
    `                bio = targetUser.Bio ?? "",\n`,
    `                bio = targetUser.Bio ?? "",\n                gender = targetUser.Gender ?? "",\n                avatarUrl = targetUser.AvatarUrl ?? "",\n`
);

// UpdateProfileRequest
content = content.replace(
    `        public string? Bio { get; set; }\n    }`,
    `        public string? Bio { get; set; }\n        public string? Gender { get; set; }\n        public string? Username { get; set; }\n    }`
);

// UpdateProfile
const updateProfileNew = `
        [HttpPut("profile")]
        [Authorize]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) return NotFound();

            if (request.Username != null && request.Username != user.Username)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(request.Username, @"^[a-zA-Z0-9._]{1,30}$"))
                {
                    return BadRequest(new { message = "Tên người dùng chỉ được chứa chữ cái, số, dấu chấm, dấu gạch dưới và dài 1-30 ký tự." });
                }
                var exists = await _context.Users.AnyAsync(u => u.Username == request.Username);
                if (exists) return BadRequest(new { message = "Tên người dùng này đã có người sử dụng!" });
                user.Username = request.Username;
            }

            if (request.FullName != null) user.FullName = request.FullName;
            if (request.Email != null) user.Email = request.Email;
            if (request.Bio != null) user.Bio = request.Bio;
            if (request.Gender != null) user.Gender = request.Gender;

            _context.Entry(user).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            return Ok(new { message = "Cập nhật thông tin thành công!" });
        }

        [HttpPost("upload-avatar")]
        [Authorize]
        public async Task<IActionResult> UploadAvatar([FromForm] IFormFile? imageFile)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            if (imageFile == null || imageFile.Length == 0) return BadRequest(new { message = "Không có file ảnh." });

            var user = await _context.Users.FindAsync(currentUserId);
            if (user == null) return NotFound();

            string uploadsFolder = Path.Combine(_environment.WebRootPath ?? "wwwroot", "uploads", "avatars");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);

            string uniqueFileName = Guid.NewGuid().ToString() + "_" + imageFile.FileName;
            string filePath = Path.Combine(uploadsFolder, uniqueFileName);

            using (var fileStream = new FileStream(filePath, FileMode.Create))
            {
                await imageFile.CopyToAsync(fileStream);
            }

            user.AvatarUrl = $"/uploads/avatars/{uniqueFileName}";
            _context.Entry(user).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            return Ok(new { message = "Cập nhật ảnh đại diện thành công!", avatarUrl = user.AvatarUrl });
        }
`;

content = content.replace(
    /\[HttpPut\("profile"\)\][\s\S]*?return Ok\(new \{ message = "Cập nhật thông tin thành công!" \}\);\s*\}/,
    updateProfileNew.trim()
);

fs.writeFileSync(file, content);
console.log('UsersController updated!');
