namespace TravelPlannerAPI.KnowledgeGraph;

// Immutable value payloads. Evidence, effective time and review belong to KgAssertion.
public sealed class KgOpeningSchedule
{
    public Guid EntityId { get; set; }
    public string Timezone { get; set; } = "Asia/Ho_Chi_Minh";
    public string ServiceScope { get; set; } = "visiting";
    public string Pattern { get; set; } = "unknown";
    public int WindowCount { get; set; } // Sealed at creation from the typed child rows.
}
public sealed class KgScheduleException
{
    public Guid EntityId { get; set; }
    public DateOnly LocalDate { get; set; }
    public string ExceptionKind { get; set; } = "closed";
    public int Priority { get; set; }
    public int WindowCount { get; set; }
}
public sealed class KgOpeningWindow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerEntityId { get; set; }
    public int? Weekday { get; set; } // Sunday=0. Null only for date exceptions.
    public int StartMinute { get; set; }
    public int EndMinute { get; set; } // Up to start+1440; 26:00 means 02:00 on the following day.
    public int? LastAdmissionMinute { get; set; }
}
public sealed class KgAdmissionPolicy
{
    public Guid EntityId { get; set; }
    public string ServiceScope { get; set; } = "visiting";
    public string VisitorAccess { get; set; } = "unknown";
    public string? Conditions { get; set; }
}
public sealed class KgPriceOffer
{
    public Guid EntityId { get; set; }
    public string Item { get; set; } = "";
    public string CurrencyCode { get; set; } = "VND";
    public string ChargeUnit { get; set; } = "per_person";
    public string PriceKind { get; set; } = "exact";
    public decimal Amount { get; set; }
    public decimal? UpperAmount { get; set; }
    public string ParticipantCategory { get; set; } = "unknown";
    public string Basis { get; set; } = "listed";
    public string Tax { get; set; } = "unknown";
    public string Inclusions { get; set; } = "";
    public string? BookingChannel { get; set; }
    public bool? Mandatory { get; set; }
}
public sealed class KgEligibilityRule
{
    public Guid EntityId { get; set; }
    public string RuleVersion { get; set; } = "v1";
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public int? MinHeightCm { get; set; }
    public int? MaxHeightCm { get; set; }
    public int? MinPeople { get; set; }
    public int? MaxPeople { get; set; }
}
public sealed class KgOperationalStatus
{
    public Guid EntityId { get; set; }
    public string Status { get; set; } = "unknown";
    public DateTime ObservedAt { get; set; }
}
public sealed class KgTravelMode
{
    public Guid EntityId { get; set; }
    public string Mode { get; set; } = "car";
    public string ProfileVersion { get; set; } = "";
}
public sealed class KgRouteEstimate
{
    public Guid EntityId { get; set; }
    public string Status { get; set; } = "unknown";
    public string Provider { get; set; } = "";
    public string ProfileVersion { get; set; } = "";
    public DateTime CheckedAt { get; set; }
    public string TrafficContext { get; set; } = "unknown";
    public string? DataVersion { get; set; }
    public Guid FromPositionId { get; set; }
    public Guid ToPositionId { get; set; }
    public double? DistanceMeters { get; set; }
    public double? RawSeconds { get; set; }
    public double? FromSnapMeters { get; set; }
    public double? ToSnapMeters { get; set; }
    public int BufferSeconds { get; set; }
}
