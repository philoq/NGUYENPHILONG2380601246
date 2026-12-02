using Microsoft.AspNetCore.Http;
using System.Collections.Generic;

namespace TravelPlannerAPI.DTOs
{
    public class CreatePostDto
    {
        public string? Content { get; set; }
        public int? ItineraryId { get; set; }
        public int? LocationId { get; set; }
        public List<IFormFile>? ImageFiles { get; set; }
    }

    public class EditPostRequest
    {
        public string Content { get; set; } = string.Empty;
    }

    public class CommentRequest 
    { 
        public string Content { get; set; } = null!; 
        public int? ParentCommentId { get; set; }
    }
}
