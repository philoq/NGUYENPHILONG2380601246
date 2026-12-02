using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Hubs;

namespace TravelPlannerAPI.Services
{
    public class PostService : IPostService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly IHubContext<NotificationHub> _notificationHub;

        public PostService(TravelPlannerDbContext context, IHubContext<NotificationHub> notificationHub)
        {
            _context = context;
            _notificationHub = notificationHub;
        }

        public async Task<IEnumerable<object>> GetFeedAsync(string sort, string filter, string search, int page, int pageSize, int currentUserId)
        {
            var query = _context.Posts
                .Include(p => p.User)
                .Include(p => p.PostLikes)
                .Include(p => p.PostComments)
                .Include(p => p.PostImages)
                .Include(p => p.Location)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.ItineraryMembers)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.Expenses)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.ItineraryDays)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var lowerSearch = search.ToLower();
                query = query.Where(p => p.Content != null && p.Content.ToLower().Contains(lowerSearch));
            }

            if (filter == "has_itinerary")
            {
                query = query.Where(p => p.ItineraryId != null);
            }
            else if (filter == "following")
            {
                var followingIds = await _context.Follows
                    .Where(f => f.FollowerId == currentUserId)
                    .Select(f => f.FollowingId)
                    .ToListAsync();
                
                query = query.Where(p => followingIds.Contains(p.UserId) || p.UserId == currentUserId);
            }

            if (sort == "hot")
            {
                query = query.OrderByDescending(p => p.PostLikes.Count + p.PostComments.Count)
                             .ThenByDescending(p => p.CreatedAt);
            }
            else
            {
                query = query.OrderByDescending(p => p.CreatedAt);
            }

            var posts = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(p => new
                {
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

            return posts;
        }

        public async Task<object?> GetPostAsync(int id, int currentUserId)
        {
            var post = await _context.Posts
                .Where(p => p.PostId == id)
                .Select(p => new
                {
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
                .FirstOrDefaultAsync();

            return post;
        }

        public async Task<IEnumerable<object>> GetSavedPostsAsync(int currentUserId)
        {
            var savedPostIds = await _context.SavedPosts
                .Where(s => s.UserId == currentUserId)
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => s.PostId)
                .ToListAsync();

            var posts = await _context.Posts
                .Include(p => p.User)
                .Include(p => p.PostLikes)
                .Include(p => p.PostComments)
                .Include(p => p.PostImages)
                .Include(p => p.Location)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.ItineraryMembers)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.Expenses)
                .Include(p => p.Itinerary)
                    .ThenInclude(i => i!.ItineraryDays)
                .Where(p => savedPostIds.Contains(p.PostId))
                .Select(p => new
                {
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
                    isSavedByMe = true
                })
                .ToListAsync();
            
            var sortedPosts = savedPostIds.Select(id => posts.FirstOrDefault(p => p.postId == id)).Where(p => p != null).ToList();
            return sortedPosts;
        }

        public async Task<IEnumerable<object>> GetCommentsAsync(int postId, int page, int pageSize, int currentUserId)
        {
            var rootCommentIds = await _context.PostComments
                .Where(c => c.PostId == postId && c.ParentCommentId == null)
                .OrderBy(c => c.CreatedAt)
                .Select(c => c.CommentId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            if (!rootCommentIds.Any())
            {
                return new List<object>();
            }

            var comments = await _context.PostComments
                .Where(c => rootCommentIds.Contains(c.CommentId) || (c.ParentCommentId != null && rootCommentIds.Contains(c.ParentCommentId.Value)))
                .Include(c => c.User)
                .Include(c => c.CommentLikes)
                .OrderBy(c => c.CreatedAt)
                .Select(c => new {
                    c.CommentId,
                    c.UserId,
                    Username = c.User != null ? c.User.Username : "Ẩn danh",
                    AvatarUrl = c.User != null ? c.User.AvatarUrl : "",
                    c.Content,
                    c.CreatedAt,
                    c.ParentCommentId,
                    LikeCount = c.CommentLikes.Count(),
                    IsLikedByMe = currentUserId != 0 && c.CommentLikes.Any(l => l.UserId == currentUserId)
                })
                .ToListAsync();

            return comments;
        }

        public async Task ProcessMentionsAsync(string content, int postId, User actor, string type)
        {
            if (string.IsNullOrWhiteSpace(content)) return;

            var regex = new System.Text.RegularExpressions.Regex(@"@([a-zA-Z0-9._]+)");
            var matches = regex.Matches(content);
            var usernames = new HashSet<string>();

            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                if (match.Groups.Count > 1)
                {
                    usernames.Add(match.Groups[1].Value);
                }
            }

            if (!usernames.Any()) return;

            var mentionedUsers = await _context.Users
                .Where(u => usernames.Contains(u.Username) && u.UserId != actor.UserId)
                .ToListAsync();

            foreach (var user in mentionedUsers)
            {
                var notificationContent = type == "Mention_Post" 
                    ? $"{actor.Username} đã nhắc đến bạn trong một bài viết."
                    : $"{actor.Username} đã nhắc đến bạn trong một bình luận.";

                var notification = new Notification
                {
                    UserId = user.UserId,
                    Content = notificationContent,
                    Type = type,
                    RelatedId = postId,
                    CreatedAt = DateTime.UtcNow,
                    IsRead = false
                };

                _context.Notifications.Add(notification);
                await _context.SaveChangesAsync();

                await _notificationHub.Clients.Group($"User_{user.UserId}")
                    .SendAsync("ReceiveNotification", new
                    {
                        notificationId = notification.NotificationId,
                        content = notification.Content,
                        type = notification.Type,
                        relatedId = notification.RelatedId,
                        isRead = notification.IsRead,
                        createdAt = notification.CreatedAt
                    });
            }
        }
    }
}
