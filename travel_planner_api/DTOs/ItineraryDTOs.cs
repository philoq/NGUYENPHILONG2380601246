using System;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;

namespace TravelPlannerAPI.DTOs
{
    public sealed record ActivityMutationResult(int DestinationId, string CheckStatus, string[] Warnings);
    // Legacy clients may send the ID; all other entity fields are deliberately ignored.
    public class RenameItineraryRequest
    {
        public string? ProvinceCode { get; set; }
        public int? ItineraryId { get; set; }
        [Required, StringLength(255)]
        public string Title { get; set; } = string.Empty;
    }

    public class CreateItineraryRequest
    {
        public string? ProvinceCode { get; set; }
        [Required, StringLength(255)]
        public string Title { get; set; } = string.Empty;
    }

    public class InviteRequest
    {
        public int ItineraryId { get; set; }
        public int InviteeUserId { get; set; }
        public string? InviteeIdOrUsername { get; set; }
    }

    public class UpdateDestinationRequest
    {
        public int? CatalogLocationId { get; set; }
        public int? DurationMinutes { get; set; }
        public string LocationName { get; set; } = null!;
        public string ExpectedArrivalTime { get; set; } = null!;
        public int VisitOrder { get; set; }
        public string? Address { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
    }

    public class CreateDestinationRequest
    {
        public int? CatalogLocationId { get; set; }
        public int? DurationMinutes { get; set; }
        public int ItineraryDayId { get; set; }
        public string LocationName { get; set; } = null!;
        public string ExpectedArrivalTime { get; set; } = "08:00:00";
        public int VisitOrder { get; set; }
        public string? Address { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
    }

    public class CreateDayRequest
    {
        public int ItineraryId { get; set; }
        public int DayNumber { get; set; }
        public DateTime Date { get; set; }
    }

    public class GenerateDaysRequest
    {
        public int ItineraryId { get; set; }
        public int NumberOfDays { get; set; }
        public DateTime StartDate { get; set; }
    }

    public class UpdateDayRequest
    {
        public int DayNumber { get; set; }
        public DateTime StartDate { get; set; }
    }

    public class AddFundRequest
    {
        public const decimal MaximumAmount = 1_000_000_000m;
        [Range(typeof(decimal), "0.01", "1000000000")]
        public decimal Amount { get; set; }
    }

    public class ChatRequest
    {
        public string Message { get; set; } = null!;
    }

    public class CloneRequest
    {
        public string Title { get; set; } = null!;
        public DateOnly? StartDate { get; set; }
        public bool IncludeExpenses { get; set; }
    }

    public class FinalizeRequest
    {
        public string NewTitle { get; set; } = null!;
    }

    public class ApplyOptimizedRequest
    {
        public JsonElement OptimizedData { get; set; }
    }
}
