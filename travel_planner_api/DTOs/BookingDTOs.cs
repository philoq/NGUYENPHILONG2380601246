using System;

namespace TravelPlannerAPI.DTOs
{
    public class CreateBookingDto
    {
        public int PropertyId { get; set; }
        public int? ItineraryId { get; set; }
        public DateTime CheckInDate { get; set; }
        public DateTime CheckOutDate { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerPhone { get; set; }
        public string? CustomerEmail { get; set; }
    }
}
