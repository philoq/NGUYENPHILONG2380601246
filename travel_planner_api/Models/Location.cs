using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;
public partial class Location
{
    public int LocationId { get; set; }

    public string Name { get; set; } = null!;

    public string? Address { get; set; }

    public string? Description { get; set; }

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public DateTime? CreatedAt { get; set; }

    public List<Category> Categories { get; set; } = new List<Category>();

    [JsonIgnore]
    public virtual ICollection<ItineraryDestination> ItineraryDestinations { get; set; } = new List<ItineraryDestination>();

    [JsonIgnore]
    public virtual ICollection<LocationReview> LocationReviews { get; set; } = new List<LocationReview>();

    [JsonIgnore]
    public virtual ICollection<Post> Posts { get; set; } = new List<Post>();
}
