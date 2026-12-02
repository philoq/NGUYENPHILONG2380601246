using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations.Schema;

namespace TravelPlannerAPI.Models;

public partial class Property
{
    public int PropertyId { get; set; }

    public int HostId { get; set; }

    public string Name { get; set; } = null!;

    public string? Description { get; set; }

    public string Address { get; set; } = null!;

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public decimal PricePerNight { get; set; }

    public string PropertyType { get; set; } = "Khác";

    public int MaxGuests { get; set; } = 1;

    public int Bedrooms { get; set; } = 1;

    public int Beds { get; set; } = 1;

    public int Bathrooms { get; set; } = 1;

    public int Area { get; set; } = 0;

    public string CheckInTime { get; set; } = "14:00";

    public string CheckOutTime { get; set; } = "12:00";

    public string? Amenities { get; set; }

    public bool IsActive { get; set; } = true;

    public int DepositPercentage { get; set; } = 0;

    public bool IsFreeCancellation { get; set; } = true;

    public int TotalRooms { get; set; } = 1;

    [NotMapped]
    public int AvailableRooms { get; set; }

    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual User Host { get; set; } = null!;

    public virtual ICollection<PropertyImage> PropertyImages { get; set; } = new List<PropertyImage>();

    [JsonIgnore]
    public virtual ICollection<AccommodationBooking> AccommodationBookings { get; set; } = new List<AccommodationBooking>();
}
