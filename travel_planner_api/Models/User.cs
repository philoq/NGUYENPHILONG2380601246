using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class User
{
    public int UserId { get; set; }

    public string Username { get; set; } = null!;

    [JsonIgnore]
    public string PasswordHash { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string? FullName { get; set; }

    public string? AvatarUrl { get; set; }

    public string? Bio { get; set; }

    public string? Gender { get; set; }

    public DateTime? CreatedAt { get; set; }

    public bool IsHost { get; set; } = false;
    [JsonIgnore]
    public virtual ICollection<ExpenseSplit> ExpenseSplits { get; set; } = new List<ExpenseSplit>();
    [JsonIgnore]
    public virtual ICollection<Expense> Expenses { get; set; } = new List<Expense>();
    [JsonIgnore]
    public virtual ICollection<Follow> FollowFollowers { get; set; } = new List<Follow>();
    [JsonIgnore]
    public virtual ICollection<Follow> FollowFollowings { get; set; } = new List<Follow>();
    [JsonIgnore]
    public virtual ICollection<Itinerary> Itineraries { get; set; } = new List<Itinerary>();
    [JsonIgnore]
    public virtual ICollection<ItineraryMember> ItineraryMembers { get; set; } = new List<ItineraryMember>();
    [JsonIgnore]
    public virtual ICollection<LocationReview> LocationReviews { get; set; } = new List<LocationReview>();
    [JsonIgnore]
    public virtual ICollection<PostComment> PostComments { get; set; } = new List<PostComment>();
    [JsonIgnore]
    public virtual ICollection<PostLike> PostLikes { get; set; } = new List<PostLike>();
    [JsonIgnore]
    public virtual ICollection<Post> Posts { get; set; } = new List<Post>();
    [JsonIgnore]
    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    [JsonIgnore]
    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();
    [JsonIgnore]
    public virtual ICollection<AccommodationBooking> AccommodationBookings { get; set; } = new List<AccommodationBooking>();
}
