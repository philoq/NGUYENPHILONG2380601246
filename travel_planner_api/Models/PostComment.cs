using System;
using System.Collections.Generic;

namespace TravelPlannerAPI.Models;

public partial class PostComment
{
    public int CommentId { get; set; }

    public int PostId { get; set; }

    public int UserId { get; set; }

    public string Content { get; set; } = null!;

    public DateTime? CreatedAt { get; set; }

    public virtual Post Post { get; set; } = null!;

    public virtual User User { get; set; } = null!;

    public int? ParentCommentId { get; set; }
    public virtual ICollection<CommentLike> CommentLikes { get; set; } = new List<CommentLike>();
}
