using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using TravelPlannerAPI.Models;
using Microsoft.AspNetCore.Hosting;
using System.IO;
using Microsoft.AspNetCore.SignalR;
using TravelPlannerAPI.Hubs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class PostsController : ControllerBase
    {
        private readonly TravelPlannerDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly IHubContext<PostHub> _postHub;
        private readonly IHubContext<NotificationHub> _notificationHub;

        public PostsController(TravelPlannerDbContext context, IWebHostEnvironment environment, IHubContext<PostHub> postHub, IHubContext<NotificationHub> notificationHub)
        {
            _context = context;
            _environment = environment;
            _postHub = postHub;
            _notificationHub = notificationHub;
        }


        //LẤY DANH SÁCH BẢNG TIN (FEED)
        [HttpGet("feed")]
        public async Task<IActionResult> GetFeed([FromQuery] string sort = "newest", [FromQuery] string filter = "all", [FromQuery] string search = "", [FromQuery] int page = 1, [FromQuery] int pageSize = 10)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = userIdString != null ? int.Parse(userIdString) : 0;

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
                    imageUrl = p.ImageUrl,//TRẢ VỀ THÊM ĐƯỜNG DẪN ẢNH CHO FLUTTER (Tương thích ngược)
                    images = p.PostImages.Select(img => img.ImageUrl).ToList(),
                    locationName = p.Location != null ? p.Location.Name : null,
                    isItineraryDeleted = p.IsItineraryDeleted,//GỬI CỜ HIỆU VỀ CHO FLUTTER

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

            return Ok(posts);
        }

        // GET: api/Posts/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> GetPost(int id)
        {
            var currentUserIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            int.TryParse(currentUserIdStr, out int currentUserId);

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

            if (post == null) return NotFound();
            return Ok(post);
        }


        [HttpGet("{id:int}/itinerary")]
        public async Task<IActionResult> GetSharedItinerary(int id, [FromServices] PostItinerarySharing sharing, CancellationToken ct)
            => Ok(await sharing.Preview(id, ct));

        [HttpPost("{id:int}/itinerary/copy")]
        public async Task<IActionResult> CopySharedItinerary(int id, PostItinerarySharing.CopyRequest request,
            [FromServices] PostItinerarySharing sharing, CancellationToken ct)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
            return Ok(await sharing.Copy(id, request, userId, ct));
        }

        //ĐĂNG BÀI VIẾT MỚI
        public class CreatePostDto
        {
            public string? Content { get; set; }
            public int? ItineraryId { get; set; }
            public int? LocationId { get; set; }
            public List<IFormFile>? ImageFiles { get; set; }
        }

        [HttpPost]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("uploads")]
        [RequestSizeLimit(35 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 35 * 1024 * 1024)]
        public async Task<IActionResult> CreatePost([FromForm] CreatePostDto dto)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);
            if (dto.ItineraryId is int itineraryId && !await _context.Itineraries.AnyAsync(i =>
                i.ItineraryId == itineraryId && (i.OwnerId == currentUserId || i.IsPublic == true)))
                return Forbid();

            await using var images = await TravelPlannerAPI.Services.SafeImageUpload.Prepare(dto.ImageFiles, ct: HttpContext.RequestAborted);
            var root = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var urls = await images.Write(root, "posts", HttpContext.RequestAborted);

            // Tạo Post mới
            var newPost = new Post
            {
                UserId = currentUserId,
                Content = dto.Content ?? "",
                ItineraryId = dto.ItineraryId,
                LocationId = dto.LocationId,
                CreatedAt = DateTime.UtcNow
            };

            foreach (var url in urls)
                newPost.PostImages.Add(new PostImage { ImageUrl = url, CreatedAt = DateTime.UtcNow });
            _context.Posts.Add(newPost);
            await _context.SaveChangesAsync();
            images.Confirm();

            // Gọi hàm xử lý mention
            var currentUser = await _context.Users.FindAsync(currentUserId);
            if (currentUser != null && dto.Content != null)
            {
                await ProcessMentionsAsync(dto.Content, newPost.PostId, currentUser, "Mention_Post");
            }

            return Ok(new { message = "Đăng bài thành công!", postId = newPost.PostId });
        }


        //LIKE, COMMENT
        [HttpPost("{id}/like")]
        public async Task<IActionResult> ToggleLike(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var post = await _context.Posts.FindAsync(id);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });

            var existingLike = await _context.PostLikes.FirstOrDefaultAsync(l => l.PostId == id && l.UserId == currentUserId);

            if (existingLike != null)
            {
                _context.PostLikes.Remove(existingLike);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Đã hủy thả tim", isLiked = false });
            }
            else
            {
                var newLike = new PostLike { PostId = id, UserId = currentUserId, CreatedAt = DateTime.UtcNow };
                _context.PostLikes.Add(newLike);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Đã thả tim", isLiked = true });
            }
        }

        //LƯU BÀI VIẾT (BOOKMARK)
        [HttpPost("{id}/save")]
        public async Task<IActionResult> ToggleSave(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var post = await _context.Posts.FindAsync(id);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });

            var existingSave = await _context.SavedPosts.FirstOrDefaultAsync(s => s.PostId == id && s.UserId == currentUserId);

            if (existingSave != null)
            {
                _context.SavedPosts.Remove(existingSave);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Đã bỏ lưu bài viết", isSaved = false });
            }
            else
            {
                var newSave = new SavedPost { PostId = id, UserId = currentUserId, CreatedAt = DateTime.UtcNow };
                _context.SavedPosts.Add(newSave);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Đã lưu bài viết", isSaved = true });
            }
        }

        //LẤY BÀI VIẾT ĐÃ LƯU
        [HttpGet("saved")]
        public async Task<IActionResult> GetSavedPosts()
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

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
            
            // Xếp đúng thứ tự đã lưu (mới nhất)
            var sortedPosts = savedPostIds.Select(id => posts.FirstOrDefault(p => p.postId == id)).Where(p => p != null).ToList();

            return Ok(sortedPosts);
        }


        [HttpPost("{id}/comment")]
        public async Task<IActionResult> AddComment(int id, [FromBody] CommentRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            if (string.IsNullOrWhiteSpace(request.Content))
                return BadRequest(new { message = "Bình luận không được để trống." });

            var post = await _context.Posts.FindAsync(id);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });

            var newComment = new PostComment
            {
                PostId = id,
                UserId = currentUserId,
                Content = request.Content,
                CreatedAt = DateTime.UtcNow
            };

            _context.PostComments.Add(newComment);
            var actor = await _context.Users.FindAsync(currentUserId);
            var notification = AddPostCommentNotification(post, currentUserId, actor?.Username);
            await _context.SaveChangesAsync();
            await PublishPostCommentNotification(notification);

            return Ok(new { message = "Đã bình luận", commentId = newComment.CommentId, content = newComment.Content, createdAt = newComment.CreatedAt });
        }

        // XÓA BÀI VIẾT
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeletePost(int id)
        {
            //Lấy ID người dùng đang thao tác
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            //Tìm bài viết trong Database
            var post = await _context.Posts.FindAsync(id);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });

            //Kiểm tra xem người xóa có đúng là chủ bài viết không
            if (post.UserId != currentUserId)
            {
                return StatusCode(403, new { message = "Bạn không có quyền xóa bài viết này!" });
            }

            //Tiến hành xóa
            _context.Posts.Remove(post);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Đã xóa bài viết thành công!" });
        }

        //SỬA BÀI VIẾT
        // Tạo một class nhỏ để hứng dữ liệu chữ gửi lên
        public class EditPostRequest
        {
            public string Content { get; set; } = string.Empty;
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> EditPost(int id, [FromBody] EditPostRequest request)
        {
            //Lấy ID người dùng đang thao tác
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            //Chặn nếu người dùng lỡ xóa hết chữ đi rồi bấm Lưu
            if (string.IsNullOrWhiteSpace(request.Content))
            {
                return BadRequest(new { message = "Nội dung bài viết không được để trống." });
            }

            //Tìm bài viết trong Database
            var post = await _context.Posts.FindAsync(id);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });

            //Kiểm tra xem người sửa có đúng là chủ bài viết không
            if (post.UserId != currentUserId)
            {
                return StatusCode(403, new { message = "Bạn không có quyền sửa bài viết này!" });
            }

            //Cập nhật nội dung mới và lưu lại
            post.Content = request.Content;
            await _context.SaveChangesAsync();

            var currentUser = await _context.Users.FindAsync(currentUserId);
            if (currentUser != null && request.Content != null)
            {
                await ProcessMentionsAsync(request.Content, post.PostId, currentUser, "Mention_Post");
            }

            return Ok(new { message = "Đã cập nhật bài viết thành công!" });
        }

        //LẤY DANH SÁCH BÌNH LUẬN CỦA BÀI VIẾT
        [HttpGet("{postId}/comments")]
        public async Task<IActionResult> GetComments(int postId, [FromQuery] int page = 1, [FromQuery] int pageSize = 10)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = userIdString != null ? int.Parse(userIdString) : 0;

            var rootCommentIds = await _context.PostComments
                .Where(c => c.PostId == postId && c.ParentCommentId == null)
                .OrderBy(c => c.CreatedAt)
                .Select(c => c.CommentId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            if (!rootCommentIds.Any())
            {
                return Ok(new List<object>());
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

            return Ok(comments);
        }

        public class CommentRequest 
        { 
            public string Content { get; set; } = null!; 
            public int? ParentCommentId { get; set; }
        }

        //ĐĂNG BÌNH LUẬN MỚI
        [HttpPost("{postId}/comments")]
        public async Task<IActionResult> PostComment(int postId, [FromBody] CommentRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);
            if (string.IsNullOrWhiteSpace(request.Content))
                return BadRequest(new { message = "Bình luận không được để trống." });
            var post = await _context.Posts.FindAsync(postId);
            if (post == null) return NotFound(new { message = "Không tìm thấy bài viết." });
            var user = await _context.Users.FindAsync(currentUserId);

            var comment = new PostComment
            {
                PostId = postId,
                UserId = currentUserId,
                Content = request.Content,
                ParentCommentId = request.ParentCommentId,
                CreatedAt = DateTime.UtcNow
            };

            _context.PostComments.Add(comment);
            var notification = AddPostCommentNotification(post, currentUserId, user?.Username);
            await _context.SaveChangesAsync();
            await PublishPostCommentNotification(notification);
            
            if (user != null && request.Content != null)
            {
                await ProcessMentionsAsync(request.Content, postId, user, "Mention_Comment", post.UserId);
            }

            var result = new { 
                message = "Đã bình luận!", 
                commentId = comment.CommentId, 
                content = comment.Content, 
                createdAt = comment.CreatedAt,
                parentCommentId = comment.ParentCommentId,
                username = user?.Username ?? "Ẩn danh",
                avatarUrl = user?.AvatarUrl ?? "",
                userId = currentUserId,
                likeCount = 0,
                isLikedByMe = false
            };

            await _postHub.Clients.Group($"Post_{postId}").SendAsync("ReceiveNewComment", result);

            return Ok(result);
        }

        // THẢ TIM BÌNH LUẬN
        [HttpPost("comments/{commentId}/like")]
        public async Task<IActionResult> ToggleCommentLike(int commentId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            var comment = await _context.PostComments.FindAsync(commentId);
            if (comment == null) return NotFound(new { message = "Không tìm thấy bình luận." });

            var existingLike = await _context.CommentLikes.FirstOrDefaultAsync(l => l.CommentId == commentId && l.UserId == currentUserId);

            if (existingLike != null)
            {
                _context.CommentLikes.Remove(existingLike);
                await _context.SaveChangesAsync();
                
                var likeCount = await _context.CommentLikes.CountAsync(l => l.CommentId == commentId);
                await _postHub.Clients.Group($"Post_{comment.PostId}").SendAsync("ReceiveCommentLikeUpdate", new { commentId, likeCount });

                return Ok(new { message = "Đã hủy thả tim", isLiked = false, likeCount });
            }
            else
            {
                var newLike = new CommentLike { CommentId = commentId, UserId = currentUserId, CreatedAt = DateTime.UtcNow };
                _context.CommentLikes.Add(newLike);
                await _context.SaveChangesAsync();
                
                var likeCount = await _context.CommentLikes.CountAsync(l => l.CommentId == commentId);
                await _postHub.Clients.Group($"Post_{comment.PostId}").SendAsync("ReceiveCommentLikeUpdate", new { commentId, likeCount });

                return Ok(new { message = "Đã thả tim", isLiked = true, likeCount });
            }
        }

        // SỬA BÌNH LUẬN
        [HttpPut("comments/{commentId}")]
        public async Task<IActionResult> EditComment(int commentId, [FromBody] CommentRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = int.Parse(userIdString!);

            var comment = await _context.PostComments.FindAsync(commentId);

            if (comment == null) return NotFound();
            if (comment.UserId != currentUserId) return StatusCode(403, new { message = "Không có quyền sửa!" });

            comment.Content = request.Content;
            await _context.SaveChangesAsync();
            
            var user = await _context.Users.FindAsync(currentUserId);
            if (user != null && request.Content != null)
            {
                await ProcessMentionsAsync(request.Content, comment.PostId, user, "Mention_Comment");
            }
            
            return Ok(new { message = "Đã cập nhật bình luận!" });
        }


        //XÓA BÌNH LUẬN
        [HttpDelete("comments/{commentId}")]
        public async Task<IActionResult> DeleteComment(int commentId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            int currentUserId = int.Parse(userIdString!);

            // 🌟 Đã sửa thành PostComments
            var comment = await _context.PostComments.FindAsync(commentId);

            if (comment == null) return NotFound();
            if (comment.UserId != currentUserId) return StatusCode(403, new { message = "Không có quyền xóa!" });

            _context.PostComments.Remove(comment);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Đã xóa bình luận!" });
        }
        //TOGGLE FOLLOW / UNFOLLOW NGƯỜI DÙNG KHÁC
        [HttpPost("{targetUserId}/toggle-follow")]
        public async Task<IActionResult> ToggleFollow(int targetUserId)
        {
            var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (currentUserId == targetUserId) return BadRequest(new { message = "Không thể tự follow chính mình!" });

            var existingFollow = await _context.Follows
                .FirstOrDefaultAsync(f => f.FollowerId == currentUserId && f.FollowingId == targetUserId);

            if (existingFollow != null)
            {
                _context.Follows.Remove(existingFollow);
                await _context.SaveChangesAsync();
                return Ok(new { isFollowing = false, message = "Đã bỏ theo dõi" });
            }
            else
            {
                var newFollow = new Follow
                {
                    FollowerId = currentUserId,
                    FollowingId = targetUserId,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Follows.Add(newFollow);
                await _context.SaveChangesAsync();
                return Ok(new { isFollowing = true, message = "Đã theo dõi" });
            }
        }

        private Notification? AddPostCommentNotification(Post post, int actorId, string? username)
        {
            if (post.UserId == actorId) return null;
            var notification = new Notification
            {
                UserId = post.UserId,
                Content = $"{username ?? "Một người dùng"} đã bình luận về bài viết của bạn.",
                Type = "Post_Comment",
                RelatedId = post.PostId,
                CreatedAt = DateTime.UtcNow,
                IsRead = false
            };
            _context.Notifications.Add(notification);
            return notification;
        }

        private Task PublishPostCommentNotification(Notification? notification)
        {
            if (notification == null) return Task.CompletedTask;
            return _notificationHub.Clients.Group($"User_{notification.UserId}")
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

        private async Task ProcessMentionsAsync(string content, int postId, User actor, string type, int? alreadyNotifiedUserId = null)
        {
            if (string.IsNullOrWhiteSpace(content)) return;

            // Dùng Regex tìm các pattern @username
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
                .Where(u => usernames.Contains(u.Username) && u.UserId != actor.UserId && u.UserId != alreadyNotifiedUserId)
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
