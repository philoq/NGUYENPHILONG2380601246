using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Hubs;

namespace TravelPlannerAPI.Services
{
    public class ItineraryMemberService : IItineraryMemberService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly IHubContext<NotificationHub> _notificationHub;
        private readonly TripConnectionRegistry? _connections;

        public ItineraryMemberService(TravelPlannerDbContext context, IHubContext<NotificationHub> notificationHub, TripConnectionRegistry? connections = null)
        {
            _context = context;
            _notificationHub = notificationHub;
            _connections = connections;
        }

        public async Task<IEnumerable<ItineraryMember>> GetItineraryMembersAsync(int currentUserId)
        {
            var tripIds = _context.Itineraries.Participating(currentUserId).Select(i => i.ItineraryId);
            return await _context.ItineraryMembers.AsNoTracking().Where(m => tripIds.Contains(m.ItineraryId)).ToListAsync();
        }

        public async Task<ItineraryMember?> GetItineraryMemberAsync(int id, int currentUserId)
        {
            // Membership has a composite key. The legacy single ID is a trip ID;
            // only return the caller's own membership, never an arbitrary user's record.
            var tripIds = _context.Itineraries.Participating(currentUserId).Select(i => i.ItineraryId);
            return await _context.ItineraryMembers.AsNoTracking().FirstOrDefaultAsync(m =>
                m.ItineraryId == id && m.UserId == currentUserId && tripIds.Contains(m.ItineraryId));
        }

        public async Task<IEnumerable<object>> GetMembersByItineraryAsync(int itineraryId, int currentUserId)
        {
            if (!await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == itineraryId))
                throw new UnauthorizedAccessException("Chỉ người tham gia chuyến được xem danh sách thành viên.");
            var membersList = new List<object>();

            var itinerary = await _context.Itineraries.Include(i => i.Owner).FirstOrDefaultAsync(i => i.ItineraryId == itineraryId);
            if (itinerary != null && itinerary.Owner != null)
            {
                membersList.Add(new {
                    itineraryId = itineraryId,
                    userId = itinerary.OwnerId,
                    username = itinerary.Owner.Username,
                    user = new { 
                        username = itinerary.Owner.Username,
                        avatarUrl = itinerary.Owner.AvatarUrl,
                        fullName = itinerary.Owner.FullName
                    },
                    role = "Owner",
                    status = "Accepted",
                    joinedAt = itinerary.CreatedAt
                });
            }

            var members = await _context.ItineraryMembers
                .Include(m => m.User)
                .Where(m => m.ItineraryId == itineraryId && (itinerary == null || m.UserId != itinerary.OwnerId))
                .Select(m => new {
                    itineraryId = m.ItineraryId,
                    userId = m.UserId,
                    username = m.User!.Username,
                    user = new { 
                        username = m.User.Username,
                        avatarUrl = m.User.AvatarUrl,
                        fullName = m.User.FullName
                    },
                    role = m.Role,
                    status = m.Status,
                    joinedAt = m.JoinedAt
                })
                .ToListAsync();

            membersList.AddRange(members);

            return membersList;
        }

        public async Task InviteMemberAsync(InviteRequest request, int currentUserId, string currentUsername)
        {
            var inviteeId = request.InviteeUserId;
            if (inviteeId <= 0)
            {
                var identifier = request.InviteeIdOrUsername?.Trim();
                if (string.IsNullOrWhiteSpace(identifier))
                    throw new ArgumentException("Vui lòng chọn hoặc nhập tên người dùng cần mời.");
                // Exact username takes precedence, including usernames composed of digits.
                var userByName = await _context.Users.FirstOrDefaultAsync(u => u.Username == identifier);
                if (userByName != null) inviteeId = userByName.UserId;
                else if (!int.TryParse(identifier, out inviteeId) || inviteeId <= 0)
                    throw new KeyNotFoundException(AppConstants.ErrorMessages.UserDoesNotExist);
            }
            if (inviteeId == currentUserId)
            {
                throw new InvalidOperationException(AppConstants.ErrorMessages.CannotInviteSelf);
            }

            var targetItinerary = await _context.Itineraries.FindAsync(request.ItineraryId);
            if (targetItinerary == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryDoesNotExist);

            string myRole = await GetUserRoleInItinerary(request.ItineraryId, currentUserId);
            if (myRole != "Owner" && myRole != "Deputy")
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.OnlyLeadersCanInvite);
            }

            var targetUser = await _context.Users.FindAsync(inviteeId);
            if (targetUser == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.UserDoesNotExist);

            var existingMember = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == request.ItineraryId && m.UserId == inviteeId);

            if (existingMember != null)
            {
                if (existingMember.Status == "Pending") throw new InvalidOperationException(AppConstants.ErrorMessages.UserAlreadyInvited);
                if (existingMember.Status == "Accepted") throw new InvalidOperationException(AppConstants.ErrorMessages.UserAlreadyMember);
            }

            var newMember = new ItineraryMember
            {
                ItineraryId = request.ItineraryId,
                UserId = inviteeId,
                Role = "Member",
                Status = "Pending",
                JoinedAt = DateTime.UtcNow
            };

            _context.ItineraryMembers.Add(newMember);

            if (string.IsNullOrEmpty(currentUsername))
            {
                var currentUser = await _context.Users.FindAsync(currentUserId);
                currentUsername = currentUser?.FullName ?? currentUser?.Username ?? "Một người dùng";
            }
            var notification = new Notification
            {
                UserId = inviteeId,
                Content = $"{currentUsername} đã mời bạn tham gia chuyến đi {targetItinerary.Title}",
                Type = "Invitation",
                RelatedId = request.ItineraryId,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };
            _context.Notifications.Add(notification);

            await _context.SaveChangesAsync();

            await _notificationHub.Clients.Group($"User_{inviteeId}")
                .SendAsync("ReceiveNotification", notification);
        }

        public async Task AcceptInviteAsync(int itineraryId, int currentUserId)
        {
            var memberRecord = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == currentUserId);

            if (memberRecord == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.InvitationNotFound);
            if (memberRecord.Status == "Accepted") throw new InvalidOperationException(AppConstants.ErrorMessages.AlreadyJoinedItinerary);

            memberRecord.Status = "Accepted";
            memberRecord.JoinedAt = DateTime.UtcNow;

            _context.Entry(memberRecord).State = EntityState.Modified;
            await _context.SaveChangesAsync();
        }

        public async Task DeclineInviteAsync(int itineraryId, int currentUserId)
        {
            var invitation = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == currentUserId);

            if (invitation == null)
                throw new KeyNotFoundException(AppConstants.ErrorMessages.InvitationNotFound);
            if (invitation.Status != "Pending")
                throw new InvalidOperationException("Chỉ có thể từ chối lời mời đang chờ xác nhận.");

            // Remove the pending membership so the user has no trip access and can be invited again.
            _context.ItineraryMembers.Remove(invitation);
            await _context.SaveChangesAsync();
        }

        public async Task<IEnumerable<object>> GetMyInvitationsAsync(int currentUserId)
        {
            var invitations = await _context.ItineraryMembers
                .Include(m => m.Itinerary)
                .Where(m => m.UserId == currentUserId && m.Status == "Pending")
                .Select(m => new
                {
                    ItineraryId = m.ItineraryId,
                    ItineraryTitle = m.Itinerary!.Title, 
                })
                .ToListAsync();

            return invitations;
        }

        public async Task KickMemberAsync(int itineraryId, int targetUserId, int currentUserId)
        {
            string myRole = await GetUserRoleInItinerary(itineraryId, currentUserId);

            if (myRole == "None" || myRole == "Member")
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToRemoveMember);

            var targetMember = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == targetUserId);

            if (targetMember == null) throw new KeyNotFoundException();

            if (myRole == "Deputy")
            {
                var targetItinerary = await _context.Itineraries.FindAsync(itineraryId);
                if (targetItinerary!.OwnerId == targetUserId || targetMember.Role == "Deputy")
                {
                    throw new UnauthorizedAccessException(AppConstants.ErrorMessages.DeputyCannotRemoveLeaders);
                }
            }

            _context.ItineraryMembers.Remove(targetMember);
            await _context.SaveChangesAsync();
            if (_connections != null) await _connections.RevokeAsync(itineraryId, targetUserId);
        }

        public async Task PromoteToDeputyAsync(int itineraryId, int targetUserId, int currentUserId)
        {
            if (await GetUserRoleInItinerary(itineraryId, currentUserId) != "Owner")
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.OnlyLeaderCanPromote);

            int deputyCount = await _context.ItineraryMembers
                .CountAsync(m => m.ItineraryId == itineraryId && m.Role == "Deputy" && m.Status == "Accepted");
            if (deputyCount >= 2)
                throw new InvalidOperationException(AppConstants.ErrorMessages.MaxDeputiesReached);

            var targetMember = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == targetUserId && m.Status == "Accepted");

            if (targetMember == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.MemberNotFound);
            if (targetMember.Role == "Deputy") throw new InvalidOperationException(AppConstants.ErrorMessages.AlreadyDeputy);

            targetMember.Role = "Deputy";
            await _context.SaveChangesAsync();
        }

        public async Task DemoteToMemberAsync(int itineraryId, int targetUserId, int currentUserId)
        {
            if (await GetUserRoleInItinerary(itineraryId, currentUserId) != "Owner")
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.OnlyLeaderCanDemote);

            var targetMember = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == targetUserId && m.Status == "Accepted");

            if (targetMember == null) throw new KeyNotFoundException();

            targetMember.Role = "Member";
            await _context.SaveChangesAsync();
        }

        private async Task<string> GetUserRoleInItinerary(int itineraryId, int userId)
        {
            var itinerary = await _context.Itineraries.FindAsync(itineraryId);
            if (itinerary != null && itinerary.OwnerId == userId) return "Owner";

            var memberRecord = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == userId && m.Status == "Accepted");

            if (memberRecord != null) return memberRecord.Role ?? "Member";

            return "None";
        }
    }
}
