namespace TravelPlannerAPI.KnowledgeGraph;

public static class KgOperationalValidation
{
    public static readonly IReadOnlyDictionary<Type, string> PayloadTypes = new Dictionary<Type, string>
    {
        [typeof(KgOpeningSchedule)] = "OpeningSchedule", [typeof(KgScheduleException)] = "ScheduleException",
        [typeof(KgAdmissionPolicy)] = "AdmissionPolicy", [typeof(KgPriceOffer)] = "PriceOffer",
        [typeof(KgEligibilityRule)] = "EligibilityRule", [typeof(KgOperationalStatus)] = "OperationalStatusObservation",
        [typeof(KgTravelMode)] = "TravelMode", [typeof(KgRouteEstimate)] = "RouteEstimate"
    };
    public static void Validate(object payload)
    {
        static bool Text(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max;
        static bool Bounds(int? min, int? max, int lower, int upper) =>
            (!min.HasValue || min >= lower && min <= upper) && (!max.HasValue || max >= lower && max <= upper) &&
            (!min.HasValue || !max.HasValue || min <= max);
        static bool Metric(double? n) => !n.HasValue || double.IsFinite(n.Value) && n >= 0;
        var valid = payload switch
        {
            KgOpeningSchedule s => Text(s.Timezone, 100) && Text(s.ServiceScope, 80) &&
                s.Pattern is "unknown" or "weekly" or "always_open" or "closed",
            KgScheduleException s => s.LocalDate != default && s.Priority is >= 0 and <= 1000 && s.ExceptionKind is "closed" or "custom",
            KgOpeningWindow w => w.Id != Guid.Empty && w.OwnerEntityId != Guid.Empty &&
                (w.Weekday == null || w.Weekday is >= 0 and <= 6) && w.StartMinute is >= 0 and < 1440 &&
                w.EndMinute > w.StartMinute && w.EndMinute <= w.StartMinute + 1440 &&
                (w.LastAdmissionMinute == null || w.LastAdmissionMinute >= w.StartMinute && w.LastAdmissionMinute < w.EndMinute),
            KgAdmissionPolicy a => Text(a.ServiceScope, 80) && a.VisitorAccess is "unknown" or "allowed" or "restricted" or "not_allowed" &&
                (a.Conditions == null || Text(a.Conditions, 1000)) && (a.VisitorAccess != "restricted" || Text(a.Conditions, 1000)),
            KgPriceOffer p => Text(p.Item, 160) && p.CurrencyCode is "VND" or "USD" or "EUR" &&
                p.ChargeUnit is "per_person" or "per_group" or "per_room_per_night" or "per_vehicle" or "per_trip" &&
                p.PriceKind is "exact" or "range" or "from" or "estimate" && p.Amount >= 0 && p.Amount < 10000000000000000m &&
                decimal.Round(p.Amount, 2) == p.Amount && (p.UpperAmount == null || p.UpperAmount >= p.Amount &&
                    p.UpperAmount < 10000000000000000m && decimal.Round(p.UpperAmount.Value, 2) == p.UpperAmount) &&
                (p.PriceKind == "range" ? p.UpperAmount.HasValue : p.UpperAmount == null) &&
                p.ParticipantCategory is "unknown" or "all" or "adult" or "child" && p.Basis is "listed" or "quote" or "planning_estimate" &&
                (p.Basis != "planning_estimate" || p.PriceKind == "estimate") && (p.PriceKind != "estimate" || p.Basis == "planning_estimate") &&
                p.Tax is "unknown" or "included" or "excluded" && Text(p.Inclusions, 1000) &&
                (p.BookingChannel == null || Text(p.BookingChannel, 160)),
            KgEligibilityRule r => Text(r.RuleVersion, 30) && Bounds(r.MinAge, r.MaxAge, 0, 150) &&
                Bounds(r.MinHeightCm, r.MaxHeightCm, 0, 300) && Bounds(r.MinPeople, r.MaxPeople, 1, 10000) &&
                new int?[] { r.MinAge, r.MaxAge, r.MinHeightCm, r.MaxHeightCm, r.MinPeople, r.MaxPeople }.Any(x => x.HasValue),
            KgOperationalStatus s => s.Status is "unknown" or "operating" or "temporarily_closed" or "permanently_closed" &&
                s.ObservedAt != default && s.ObservedAt.Kind == DateTimeKind.Utc,
            KgTravelMode m => m.Mode is "car" or "motorbike" or "foot" && Text(m.ProfileVersion, 100),
            KgRouteEstimate r => r.Status is "routed" or "no_route" or "timeout" or "unknown" &&
                Text(r.Provider, 80) && Text(r.ProfileVersion, 100) && r.CheckedAt != default && r.CheckedAt.Kind == DateTimeKind.Utc &&
                r.TrafficContext is "unknown" or "static" or "live" && (r.DataVersion == null || Text(r.DataVersion, 160)) &&
                r.FromPositionId != Guid.Empty && r.ToPositionId != Guid.Empty && r.BufferSeconds is >= 0 and <= 86400 &&
                Metric(r.DistanceMeters) && Metric(r.RawSeconds) && Metric(r.FromSnapMeters) && Metric(r.ToSnapMeters) &&
                (r.Status == "routed" ? r.DistanceMeters.HasValue && r.RawSeconds.HasValue && r.FromSnapMeters.HasValue && r.ToSnapMeters.HasValue :
                    r.DistanceMeters == null && r.RawSeconds == null && r.FromSnapMeters == null && r.ToSnapMeters == null && r.BufferSeconds == 0),
            _ => true
        };
        if (!valid) throw new ArgumentException("Payload vận hành sai kiểu, đơn vị hoặc miền giá trị (KG-4.1).");
        if (payload is KgOpeningSchedule schedule)
        {
            // IANA is persisted; .NET maps it on Windows as well. Do not silently use server timezone.
            if (!schedule.Timezone.Contains('/') && schedule.Timezone != "Etc/UTC") throw new ArgumentException("Cần múi giờ IANA.");
            try { _ = TimeZoneInfo.FindSystemTimeZoneById(schedule.Timezone); }
            catch (TimeZoneNotFoundException) { throw new ArgumentException("Múi giờ không được hỗ trợ trên máy chủ."); }
            catch (InvalidTimeZoneException) { throw new ArgumentException("Múi giờ không hợp lệ."); }
        }
    }
}
