using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class ItineraryDay
{
    public int DayId { get; set; }

    public int ItineraryId { get; set; }

    public int DayNumber { get; set; }

    public DateOnly? Date { get; set; }

    [JsonIgnore]
    public  virtual Itinerary? Itinerary { get; set; } = null!;

    public virtual ICollection<ItineraryDestination> ItineraryDestinations { get; set; } = new List<ItineraryDestination>();
}
