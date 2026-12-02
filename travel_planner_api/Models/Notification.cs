using System;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class Notification
{
    public int NotificationId { get; set; }

    public int UserId { get; set; }

    public string Content { get; set; } = null!;

    public string? Type { get; set; }

    public int? RelatedId { get; set; }

    public bool IsRead { get; set; } = false;

    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual User? User { get; set; }
}
