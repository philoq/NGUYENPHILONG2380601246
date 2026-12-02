using System;

namespace TravelPlannerAPI.Models;

public partial class SavedPost
{
    public int UserId { get; set; }
    public int PostId { get; set; }
    public DateTime? CreatedAt { get; set; }

    public virtual Post Post { get; set; } = null!;
    public virtual User User { get; set; } = null!;
}
