using System;
using System.Collections.Generic;

namespace TravelPlannerAPI.Models;

public partial class Post
{
    public string? ImageUrl { get; set; }

    public int PostId { get; set; }

    public int UserId { get; set; }

    public int? ItineraryId { get; set; }

    public int? LocationId { get; set; }

    public string? Content { get; set; }

    public bool IsItineraryDeleted { get; set; } = false;

    public DateTime? CreatedAt { get; set; }

    public virtual Itinerary? Itinerary { get; set; }

    public virtual Location? Location { get; set; }

    public virtual ICollection<PostImage> PostImages { get; set; } = new List<PostImage>();

    public virtual ICollection<PostComment> PostComments { get; set; } = new List<PostComment>();

    public virtual ICollection<PostLike> PostLikes { get; set; } = new List<PostLike>();

    public virtual User User { get; set; } = null!;
}
