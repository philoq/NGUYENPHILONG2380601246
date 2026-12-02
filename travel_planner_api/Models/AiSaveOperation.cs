namespace TravelPlannerAPI.Models;

// Retain a tombstone when a trip is deleted: a delayed retry must not recreate it.
public sealed class AiSaveOperation
{
    public int UserId { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = "";
    public int? ItineraryId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
