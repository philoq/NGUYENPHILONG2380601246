namespace TravelPlannerAPI.KnowledgeGraph;

// Additive v1.2 payload; existing v1.1 prices deliberately have no implicit terms.
public sealed class KgPriceTerms
{
    public Guid EntityId { get; set; }
    public Guid ScopeEntityId { get; set; }
    public string ItemKey { get; set; } = "";
    public string ServiceScope { get; set; } = "";
    public string EligibilityState { get; set; } = "unknown";
    public string ComponentsState { get; set; } = "unknown";
    public string FeesState { get; set; } = "unknown";
    public string QuantityBasis { get; set; } = "unknown";
    public string? AlternativeKey { get; set; }
    public int? Capacity { get; set; }
    public DateOnly? UseFrom { get; set; }
    public DateOnly? UseUntil { get; set; } // Exclusive local date.
    public DateTime? BookingFrom { get; set; }
    public DateTime? BookingUntil { get; set; } // UTC, exclusive; not source freshness.
    public string Timezone { get; set; } = "Asia/Ho_Chi_Minh";
    public int ComponentCount { get; set; }
    public int EligibilityCount { get; set; }
}

// Flat atomic service keys only. Nested packages are intentionally unsupported.
public sealed class KgPriceComponent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PriceEntityId { get; set; }
    public string ComponentKey { get; set; } = "";
    public string Role { get; set; } = "included";
    public int Quantity { get; set; } = 1;
}

public sealed record KgPricingGuest(string Key, int? AgeAtUse = null, int? HeightCm = null);
public sealed record KgCostRequirement(string OccurrenceKey, Guid ScopeEntityId, string ItemKey,
    string Requirement, int? Quantity = null); // No price is represented by absence, never a fabricated zero offer.
public sealed record KgPricingRequest(DateOnly UseDate, string Timezone, KgPricingGuest[] Guests,
    KgCostRequirement[] Requirements, string RequirementsState = "unknown", int? Rooms = null,
    DateOnly? CheckIn = null, DateOnly? CheckOut = null, string? BookingChannel = null,
    DateTimeOffset? BookingAt = null, decimal? Budget = null, string BudgetCurrency = "VND");
public sealed record KgCostLine(string OccurrenceKey, string ItemKey, string Status, string[] Reasons,
    string CurrencyCode, string PriceKind, decimal? Quantity, decimal? LowerAmount, decimal? UpperAmount,
    string? Formula, Guid[] AssertionIds, Guid[] EvidenceIds);
public sealed record KgBudgetResult(string Status, string Scope, KgCostLine[] Lines, string[] MissingItems,
    string[] Assumptions, DateTimeOffset CalculatedAt, string RuleVersion);

public static class KgPricingContract
{
    public const string Version = "1.2.0";
    public static bool Key(string? value) => value is { Length: > 0 and <= 100 } &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or ':' or '.');
    public static void Validate(KgPriceTerms t)
    {
        if(t.EntityId==Guid.Empty || t.ScopeEntityId==Guid.Empty || !Key(t.ItemKey) || !ItemKey(t.ItemKey) || !Key(t.ServiceScope) ||
            t.AlternativeKey!=null && !Key(t.AlternativeKey) ||
            t.EligibilityState is not ("unknown" or "unrestricted" or "rules") ||
            t.ComponentsState is not ("unknown" or "complete") || t.FeesState is not ("unknown" or "complete") ||
            t.QuantityBasis is not ("unknown" or "person" or "group" or "room_night" or "vehicle" or "trip") ||
            t.Capacity is <1 or >10000 || t.UseFrom==DateOnly.MinValue || t.UseUntil==DateOnly.MinValue ||
            t.UseFrom.HasValue && t.UseUntil.HasValue && t.UseUntil<=t.UseFrom ||
            t.BookingFrom.HasValue && (t.BookingFrom.Value.Kind!=DateTimeKind.Utc || t.BookingFrom==DateTime.MinValue) ||
            t.BookingUntil.HasValue && (t.BookingUntil.Value.Kind!=DateTimeKind.Utc || t.BookingUntil==DateTime.MinValue) ||
            t.BookingFrom.HasValue && t.BookingUntil.HasValue && t.BookingUntil<=t.BookingFrom)
            throw new ArgumentException("Điều khoản giá sai mã dịch vụ, phạm vi, đơn vị hoặc thời gian (KG-4.3).");
        KgOperationalValidation.Validate(new KgOpeningSchedule { Timezone=t.Timezone });
    }
    public static void Validate(KgPriceComponent c)
    {
        if(c.Id==Guid.Empty || c.PriceEntityId==Guid.Empty || !Key(c.ComponentKey) || !AtomicKey(c.ComponentKey) ||
            c.Role is not ("included" or "excluded" or "required_extra") || c.Quantity is <1 or >10000)
            throw new ArgumentException("Thành phần giá phải là dịch vụ nguyên tử, số lượng dương và vai trò hợp lệ.");
    }
    public static bool AtomicKey(string key)=>key.StartsWith("service:",StringComparison.Ordinal) && key.Length>8;
    public static bool ItemKey(string key)=>AtomicKey(key) || key.StartsWith("package:",StringComparison.Ordinal) && key.Length>8;
    public static void Validate(KgPricingRequest r)
    {
        if(r.UseDate==default || r.Guests==null || r.Guests.Length is <1 or >10000 || r.Requirements==null || r.Requirements.Length is <1 or >1000 ||
            r.RequirementsState is not ("unknown" or "complete") || r.Rooms is <1 or >10000 ||
            r.CheckIn.HasValue!=r.CheckOut.HasValue || r.CheckIn.HasValue && (r.CheckIn==default(DateOnly) || r.CheckOut<=r.CheckIn) ||
            r.Budget is <0 or >=10000000000000000m || r.Budget.HasValue && decimal.Round(r.Budget.Value,2)!=r.Budget ||
            r.BudgetCurrency is not ("VND" or "USD" or "EUR") || r.BookingChannel!=null && (string.IsNullOrWhiteSpace(r.BookingChannel) || r.BookingChannel.Length>160))
            throw new ArgumentException("Đầu vào tính giá không hợp lệ.");
        KgOperationalValidation.Validate(new KgOpeningSchedule { Timezone=r.Timezone });
        if(r.Guests.Any(g=>g==null || !Key(g.Key) || g.AgeAtUse is <0 or >150 || g.HeightCm is <0 or >300) ||
            r.Guests.Select(g=>g.Key).Distinct(StringComparer.Ordinal).Count()!=r.Guests.Length ||
            r.Requirements.Any(x=>x==null || !Key(x.OccurrenceKey) || !Key(x.ItemKey) || !ItemKey(x.ItemKey) || x.ScopeEntityId==Guid.Empty ||
                x.Requirement is not ("unknown" or "mandatory" or "optional_selected" or "optional_unselected") || x.Quantity is <1 or >10000) ||
            r.Requirements.Select(x=>x.OccurrenceKey).Distinct(StringComparer.Ordinal).Count()!=r.Requirements.Length)
            throw new ArgumentException("Khách/khoản thu trùng mã hoặc có điều kiện, số lượng không hợp lệ.");
    }
}
