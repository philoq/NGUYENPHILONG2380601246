using System;
using System.Collections.Generic;

namespace TravelPlannerAPI.Models;

public partial class LocationReview
{
    public int ReviewId { get; set; }

    public int LocationId { get; set; }

    public int UserId { get; set; }

    public int? Rating { get; set; }

    public string? Comment { get; set; }

    public DateTime? CreatedAt { get; set; }

    public virtual Location Location { get; set; } = null!;

    public virtual User User { get; set; } = null!;
}
