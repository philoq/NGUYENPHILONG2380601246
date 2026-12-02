namespace TravelPlannerAPI.DTOs;

public record AiMoneyRange(decimal Lower, decimal Upper);
public record AiEstimateReference(string Id, string Title, string Url, string Publisher, DateOnly CheckedOn,
    string Unit, decimal? ObservedLower, decimal? ObservedUpper, string Scope, string Limitations, string Use,
    int ReviewAfterDays = 90, DateOnly? PublishedOn = null, DateOnly? EffectiveFrom = null, DateOnly? EffectiveTo = null);
public record AiEstimatedCost(string Key, string Name, string Category, string Basis, string Unit,
    decimal Quantity, AiMoneyRange UnitPrice, AiMoneyRange Amount, string Assumption, string[]? Sources = null, string Spending = "core");
public record AiEstimatePoint(string Name, int? LocationId, double? Latitude, double? Longitude);
public record AiEstimatedLeg(string From, string To, string Status, double? StraightKm, double? LowerKm, double? UpperKm,
    int? LowerMinutes, int? UpperMinutes, int BufferMinutes, int WindowMinutes, int ReservedMinutes,
    int? SpareMinutes, string Timing, AiMoneyRange? Cost, string Assumption, string? WindowStart = null, string? WindowEnd = null,
    AiEstimatePoint? FromPoint = null, AiEstimatePoint? ToPoint = null, int RoundingMinutes = 0, int RecoveryMinutes = 0);
public record AiActivityTimePolicy(string Key,string Name,string Kind,string Explanation);
public class AiEstimateDay
{
    public int DayNumber { get; set; }
    public List<AiEstimatedCost> Costs { get; set; } = new();
    public List<AiEstimatedLeg> Legs { get; set; } = new();
}
public class AiTripEstimate
{
    public string? SchedulingPolicy { get; set; }
    public List<AiActivityTimePolicy> TimePolicies { get; set; } = new();
    public List<AiEstimateReference> References { get; set; } = new();
    public string ProfileVersion { get; set; } = "";
    public string? BudgetScope { get; set; }
    public string Method { get; set; } = "haversine_adjusted_range";
    public string ScheduleKey { get; set; } = "";
    public string ScheduleStatus { get; set; } = "current";
    public DateTimeOffset CalculatedAt { get; set; } = DateTimeOffset.UtcNow;
    public AiMoneyRange Total { get; set; } = new(0, 0);
    public AiMoneyRange? CoreTotal { get; set; }
    public AiMoneyRange? OptionalTotal { get; set; }
    public string? WithOptionalBudgetStatus { get; set; }
    public string BudgetStatus { get; set; } = "incomplete";
    public int RemovedVisits { get; set; }
    public int ShiftedVisits { get; set; }
    public bool NeedsAdjustment { get; set; }
    public List<string> Missing { get; set; } = new();
    public List<string> Assumptions { get; set; } = new();
    public List<AiEstimatedCost> TripCosts { get; set; } = new();
    public List<AiEstimateDay> Days { get; set; } = new();
}
