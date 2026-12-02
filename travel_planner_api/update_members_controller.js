const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_api\\Controllers\\ItineraryMembersController.cs';
let content = fs.readFileSync(file, 'utf8');

// Update InviteRequest
content = content.replace(
    /public class InviteRequest\s*\{\s*public int ItineraryId \{ get; set; \}\s*public int InviteeUserId \{ get; set; \}\s*\}/,
    `public class InviteRequest\n    {\n        public int ItineraryId { get; set; }\n        public string InviteeIdOrUsername { get; set; } = null!;\n    }`
);

// Update InviteMember logic
const newInviteLogic = `
        [HttpPost("invite")]
        public async Task<IActionResult> InviteMember([FromBody] InviteRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var targetItinerary = await _context.Itineraries.FindAsync(request.ItineraryId);
            if (targetItinerary == null) return NotFound(new { message = "Chuyến đi không tồn tại!" });

            string myRole = await GetUserRoleInItinerary(request.ItineraryId, currentUserId);
            if (myRole != "Owner" && myRole != "Deputy")
            {
                return StatusCode(403, new { message = "Chỉ Trưởng nhóm và Phó nhóm mới có quyền mời thành viên!" });
            }

            User? targetUser = null;
            if (int.TryParse(request.InviteeIdOrUsername, out int parsedId))
            {
                targetUser = await _context.Users.FindAsync(parsedId);
            }
            
            if (targetUser == null)
            {
                targetUser = await _context.Users.FirstOrDefaultAsync(u => u.Username == request.InviteeIdOrUsername);
            }

            if (targetUser == null) return NotFound(new { message = "Người dùng này không tồn tại!" });

            if (targetUser.UserId == currentUserId)
            {
                return BadRequest(new { message = "Bạn không thể tự mời chính mình!" });
            }

            int targetUserIdInt = targetUser.UserId;

            var existingMember = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == request.ItineraryId && m.UserId == targetUserIdInt);

            if (existingMember != null)
            {
                if (existingMember.Status == "Pending") return BadRequest(new { message = "Người này đã được mời và đang chờ xác nhận." });
                if (existingMember.Status == "Accepted") return BadRequest(new { message = "Người này đã là thành viên của chuyến đi." });
            }

            var newMember = new ItineraryMember
            {
                ItineraryId = request.ItineraryId,
                UserId = targetUserIdInt,
                Role = "Member",
                Status = "Pending",
                JoinedAt = DateTime.UtcNow
            };

            _context.ItineraryMembers.Add(newMember);

            var currentUsername = User.FindFirstValue(ClaimTypes.Name);
            if (string.IsNullOrEmpty(currentUsername))
            {
                var currentUser = await _context.Users.FindAsync(currentUserId);
                currentUsername = currentUser?.FullName ?? currentUser?.Username ?? "Một người dùng";
            }
            var notification = new Notification
            {
                UserId = targetUserIdInt,
                Content = $"{currentUsername} đã mời bạn tham gia chuyến đi {targetItinerary.Title}",
                Type = "Invitation",
                RelatedId = request.ItineraryId,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };
            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            await _notificationHub.Clients.Group($"User_{targetUserIdInt}")
                .SendAsync("ReceiveNotification", notification);

            return Ok(new { message = "Đã gửi lời mời thành công!" });
        }
`;

content = content.replace(
    /\[HttpPost\("invite"\)\][\s\S]*?return Ok\(new \{ message = "Đã gửi lời mời thành công!" \}\);\s*\}/,
    newInviteLogic.trim()
);

fs.writeFileSync(file, content);
console.log('ItineraryMembersController updated!');
