using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class ItineraryDestination
{
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public decimal? CostEstimation { get; set; }
    public int DestinationId { get; set; }

    public int DayId { get; set; }

    public int LocationId { get; set; }
    public int? StayBookingId { get; set; }
    public bool IsCancelled { get; set; }

    public int VisitOrder { get; set; }

    public TimeOnly? ExpectedArrivalTime { get; set; }
    public int? DurationMinutes { get; set; }
    public string? ActivityType { get; set; }
    public string? OpeningHoursStatus { get; set; }

    public string? Notes { get; set; }

    [JsonIgnore]
    public virtual ItineraryDay? Day { get; set; }

    public virtual Location? Location { get; set; }
}
