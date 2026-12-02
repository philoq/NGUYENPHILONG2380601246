namespace TravelPlannerAPI.Models;

// Append-only while the owning trip exists. Trip deletion removes its private history as well.
public sealed class PlanSnapshot
{
    public Guid Id { get; set; }
    public int ItineraryId { get; set; }
    public int ActorId { get; set; }
    public string Stage { get; set; } = "";
    public Guid? ParentId { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public string PayloadHash { get; set; } = "";
    public string PayloadJson { get; set; } = "";
}
