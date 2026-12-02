using System;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class Comment
{
    public int CommentId { get; set; }
    public int PostId { get; set; }
    public int UserId { get; set; }
    public string Content { get; set; } = null!;
    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual Post? Post { get; set; }
    public virtual User? User { get; set; }
}