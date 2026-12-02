using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class Itinerary
{
    [Column(TypeName = "decimal(18,2)")]
    public decimal? Budget { get; set; }
    public string? ImageUrl { get; set; }
    public decimal TotalFund { get; set; }
    public int ItineraryId { get; set; }
    public int OwnerId { get; set; }
    public string Title { get; set; } = null!;
    [System.ComponentModel.DataAnnotations.MaxLength(32)]
    public string? ProvinceCode { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool? IsPublic { get; set; }
    public int? OriginalItineraryId { get; set; }
    public string? PackingListJson { get; set; }
    [JsonIgnore]
    public string? AiPlanningInputJson { get; set; }
    public DateTime? CreatedAt { get; set; }
    public bool IsTemplate { get; set; } = false;

    public virtual ICollection<Expense> Expenses { get; set; } = new List<Expense>();

    [JsonIgnore]
    public virtual ICollection<Itinerary> InverseOriginalItinerary { get; set; } = new List<Itinerary>();

    public virtual ICollection<ItineraryDay> ItineraryDays { get; set; } = new List<ItineraryDay>();

    public virtual ICollection<ItineraryMember> ItineraryMembers { get; set; } = new List<ItineraryMember>();

    [JsonIgnore]
    public virtual Itinerary? OriginalItinerary { get; set; }

    [JsonIgnore]
    public virtual User? Owner { get; set; }

    [JsonIgnore]
    public virtual ICollection<Post> Posts { get; set; } = new List<Post>();
}
