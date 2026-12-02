using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;

namespace TravelPlannerAPI.DTOs
{
    public class CreatePropertyDto
    {
        public string Name { get; set; } = null!;
        public string? Description { get; set; }
        public string Address { get; set; } = null!;
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public decimal PricePerNight { get; set; }
        public string PropertyType { get; set; } = "Khác";
        public int MaxGuests { get; set; } = 1;
        public int Bedrooms { get; set; } = 1;
        public int Beds { get; set; } = 1;
        public int TotalRooms { get; set; } = 1;
        public int Bathrooms { get; set; } = 1;
        public int Area { get; set; } = 0;
        public string CheckInTime { get; set; } = "14:00";
        public string CheckOutTime { get; set; } = "12:00";
        public string? Amenities { get; set; }
        public int DepositPercentage { get; set; } = 0;
        public bool IsFreeCancellation { get; set; } = true;
        public List<IFormFile>? Images { get; set; }
    }

    public class UpdatePropertyDto
    {
        public string Name { get; set; } = null!;
        public string? Description { get; set; }
        public decimal PricePerNight { get; set; }
        public string PropertyType { get; set; } = "Khác";
        public int MaxGuests { get; set; } = 1;
        public int Bedrooms { get; set; } = 1;
        public int Beds { get; set; } = 1;
        public int TotalRooms { get; set; } = 1;
        public int Bathrooms { get; set; } = 1;
        public string CheckInTime { get; set; } = "14:00";
        public string CheckOutTime { get; set; } = "12:00";
        public string? Amenities { get; set; }
        public int DepositPercentage { get; set; } = 0;
        public bool IsFreeCancellation { get; set; } = true;
        
        public List<int>? DeletedImageIds { get; set; }
        public List<IFormFile>? NewImages { get; set; }
    }
}
