using System;
using System.Text.Json.Serialization;
using System.Collections.Generic;

namespace TravelPlannerAPI.Models;

public partial class AccommodationBooking
{
    public int BookingId { get; set; }

    public int PropertyId { get; set; }

    public int UserId { get; set; }
    public int? ItineraryId { get; set; }
    public DateTime? ItinerarySyncedAt { get; set; }
    public TimeOnly? CheckInTime { get; set; }
    public TimeOnly? CheckOutTime { get; set; }

    public DateTime CheckInDate { get; set; }

    public DateTime CheckOutDate { get; set; }

    public decimal TotalPrice { get; set; }

    public string Status { get; set; } = "Pending"; // Pending, Confirmed, Cancelled, Completed

    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public decimal DepositAmount { get; set; }

    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual Property? Property { get; set; }

    [JsonIgnore]
    public virtual User? User { get; set; }

    [JsonIgnore]
    public virtual ICollection<PaymentTransaction> PaymentTransactions { get; set; } = new List<PaymentTransaction>();
}
