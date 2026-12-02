using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class ItineraryMember
{
    public int ItineraryId { get; set; }

    public int UserId { get; set; }

    public string? Role { get; set; }

    public DateTime? JoinedAt { get; set; }

    public string Status { get; set; } = "Pending";

    [JsonIgnore]
    public virtual Itinerary? Itinerary { get; set; } = null!;
    
    public virtual User? User { get; set; } = null!;
}
