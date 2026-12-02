using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IItineraryMemberService
    {
        Task<IEnumerable<ItineraryMember>> GetItineraryMembersAsync(int currentUserId);
        Task<ItineraryMember?> GetItineraryMemberAsync(int id, int currentUserId);
        Task<IEnumerable<object>> GetMembersByItineraryAsync(int itineraryId, int currentUserId);
        Task InviteMemberAsync(InviteRequest request, int currentUserId, string currentUsername);
        Task AcceptInviteAsync(int itineraryId, int currentUserId);
        Task DeclineInviteAsync(int itineraryId, int currentUserId);
        Task<IEnumerable<object>> GetMyInvitationsAsync(int currentUserId);
        Task KickMemberAsync(int itineraryId, int targetUserId, int currentUserId);
        Task PromoteToDeputyAsync(int itineraryId, int targetUserId, int currentUserId);
        Task DemoteToMemberAsync(int itineraryId, int targetUserId, int currentUserId);
    }
}
