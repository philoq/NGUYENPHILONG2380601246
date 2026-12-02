using System;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class PaymentTransaction
{
    public int TransactionId { get; set; }

    public int? BookingId { get; set; } // Nullable because it might be used for other types of payments later

    public string Provider { get; set; } = null!; // VNPay, Momo, Stripe

    public string TransactionReference { get; set; } = null!; // ID from the provider

    public decimal Amount { get; set; }

    public string Status { get; set; } = "Pending"; // Pending, Success, Failed

    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual AccommodationBooking? Booking { get; set; }
}
