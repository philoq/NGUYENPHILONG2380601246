using System;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class CommentLike
{
    public int Id { get; set; }
    public int CommentId { get; set; }
    public int UserId { get; set; }
    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual PostComment? Comment { get; set; }
    [JsonIgnore]
    public virtual User? User { get; set; }
}