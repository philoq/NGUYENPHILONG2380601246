namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgVisitRequest(DateTimeOffset Arrival, int DurationMinutes, int ExitBufferMinutes = 0, string ServiceScope = "visiting");
public sealed record KgCalendarExceptionClaim(KgAssertion Assertion, KgScheduleException Payload,
    KgOpeningWindow[] Windows, KgOperationalCheck Evidence, bool NoSeparateLastAdmission = false);
public sealed record KgCalendarClaim(KgAssertion Assertion, KgOpeningSchedule Payload, KgOpeningWindow[] Windows,
    string Tier, KgOperationalCheck Evidence, KgCalendarExceptionClaim[] Exceptions, bool NoSeparateLastAdmission = false);
public sealed record KgAdmissionClaim(KgAdmissionPolicy Payload, KgOperationalCheck Evidence);
public sealed record KgOperationClaim(KgOperationalStatus Payload, KgOperationalCheck Evidence);
public sealed record KgVisitWindow(DateTimeOffset Start, DateTimeOffset End, DateTimeOffset? LastAdmission,
    Guid[] AssertionIds, Guid[] EvidenceIds, bool AdmissionCutoffKnown = false);
public sealed record KgVisitResult(string Status, string HoursStatus, string AdmissionStatus, string OperationStatus,
    string[] Reasons, KgVisitWindow[] OpeningWindows, Guid[] AssertionIds, Guid[] EvidenceIds,
    string RuleVersion = "kg4-calendar-v1");

// Evaluates sourced business calendars. It never obtains opening hours from the language model.
public static class KgVisitCalendar
{
    public static void Validate(KgVisitRequest request)
    {
        if (request.DurationMinutes is < 1 or > 1440 || request.ExitBufferMinutes is < 0 or > 240 ||
            string.IsNullOrWhiteSpace(request.ServiceScope) || request.ServiceScope.Length > 80 ||
            request.Arrival.Year is < 1901 or > 2098)
            throw new ArgumentException("Thời lượng 1–1440 phút, dự phòng rời điểm 0–240 phút và phạm vi dịch vụ hợp lệ là bắt buộc.");
    }

    public static KgVisitResult Evaluate(KgVisitRequest request, KgCalendarClaim[] calendars,
        KgAdmissionClaim[] admission, KgOperationClaim[] operation, bool active = true)
    {
        Validate(request);
        var end = request.Arrival.AddMinutes(request.DurationMinutes + request.ExitBufferMinutes);
        var reasons = new List<string>();
        var usedAssertions = new HashSet<Guid>(); var usedEvidence = new HashSet<Guid>();
        void Use(KgOperationalCheck e) { usedAssertions.UnionWith(e.AssertionIds); usedEvidence.UnionWith(e.EvidenceIds); if(e.Status!="valid") reasons.AddRange(e.Reasons); }
        string ResolveAdmission()
        {
            if (admission.Length == 0) { reasons.Add("admission_unknown"); return "unknown"; }
            foreach (var a in admission) Use(a.Evidence);
            if (admission.Any(a => a.Evidence.Status != "valid")) { reasons.Add("admission_evidence_unknown"); return "unknown"; }
            var values = admission.Select(a => a.Payload.VisitorAccess).Distinct().ToArray();
            if (values.Length != 1) { reasons.Add("admission_conflict"); return "unknown"; }
            if (values[0] == "not_allowed") { reasons.Add("visitors_not_allowed"); return "invalid"; }
            if (values[0] != "allowed") { reasons.Add(values[0] == "restricted" ? "admission_conditions_unresolved" : "admission_unknown"); return "unknown"; }
            return "valid";
        }
        string ResolveOperation()
        {
            if (operation.Length == 0) { reasons.Add("operation_unknown"); return "unknown"; }
            foreach (var a in operation) Use(a.Evidence);
            if (operation.Any(a => a.Evidence.Status != "valid")) { reasons.Add("operation_evidence_unknown"); return "unknown"; }
            var values = operation.Select(a => a.Payload.Status).Distinct().ToArray();
            if (values.Length != 1) { reasons.Add("operation_conflict"); return "unknown"; }
            if (values[0] is "temporarily_closed" or "permanently_closed") { reasons.Add("venue_closed"); return "invalid"; }
            if (values[0] != "operating") { reasons.Add("operation_unknown"); return "unknown"; }
            return "valid";
        }
        var admissionState = ResolveAdmission(); var operationState = ResolveOperation();
        var allWindows = new List<KgVisitWindow>(); var uncertain = false; var dayCoverage = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        if (calendars.Length == 0) { reasons.Add("hours_unknown"); uncertain = true; }
        // Different timezones for the same service are conflicting evidence, not a preference to pick from.
        if (calendars.Select(c => c.Payload.Timezone).Distinct().Count() > 1) { reasons.Add("timezone_conflict"); uncertain = true; }
        foreach (var zone in calendars.Select(c => c.Payload.Timezone).Distinct().Take(1))
        {
            TimeZoneInfo timezone;
            try { timezone = TimeZoneInfo.FindSystemTimeZoneById(zone); }
            catch (TimeZoneNotFoundException) { reasons.Add("timezone_unknown"); uncertain = true; continue; }
            catch (InvalidTimeZoneException) { reasons.Add("timezone_unknown"); uncertain = true; continue; }
            var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(request.Arrival, timezone).DateTime).AddDays(-1);
            var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(end, timezone).DateTime);
            for (var day = first; day <= last; day = day.AddDays(1))
            {
                var localStart = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                DateTimeOffset? Instant(int minute)
                {
                    var local = localStart.AddMinutes(minute);
                    if (timezone.IsInvalidTime(local) || timezone.IsAmbiguousTime(local)) return null;
                    return new DateTimeOffset(local, timezone.GetUtcOffset(local));
                }
                var dayStart = Instant(0); var dayEnd = Instant(1440);
                if (dayStart == null || dayEnd == null) { uncertain = true; reasons.Add("dst_boundary_unresolved"); continue; }
                var relevantDay = dayEnd > request.Arrival && dayStart < end;
                var applicable = calendars.Where(c => c.Payload.ServiceScope == request.ServiceScope &&
                    // A dated schedule outside its source interval does not shadow the weekly calendar.
                    (!c.Assertion.ValidFrom.HasValue || !c.Assertion.ValidTo.HasValue ||
                        Utc(c.Assertion.ValidFrom.Value) < dayEnd && Utc(c.Assertion.ValidTo.Value) > dayStart)).ToArray();
                var exceptions = applicable.SelectMany(c => c.Exceptions).Where(e => e.Payload.LocalDate == day).ToArray();
                if (!relevantDay && !applicable.Any(c=>c.Windows.Any(w=>w.Weekday==(int)day.DayOfWeek && w.EndMinute>1440 && Instant(w.EndMinute)>request.Arrival)) &&
                    !exceptions.Any(x=>x.Windows.Any(w=>w.EndMinute>1440 && Instant(w.EndMinute)>request.Arrival))) continue;
                if (exceptions.Length > 0)
                {
                    var priority = exceptions.Max(x => x.Payload.Priority);
                    var selected = exceptions.Where(x => x.Payload.Priority == priority).ToArray();
                    foreach (var x in selected) Use(x.Evidence);
                    if (selected.Any(x => x.Evidence.Status != "valid") || selected.Select(ExceptionSignature).Distinct().Count() != 1)
                    { if (relevantDay || selected.Any(x=>x.Windows.Any(w=>w.EndMinute>1440 && Instant(w.EndMinute)>request.Arrival))) uncertain = true; reasons.Add("exception_conflict_or_unknown"); continue; }
                    Cover(selected.Select(x=>x.Assertion));
                    var one = selected[0];
                    if (one.Payload.ExceptionKind == "custom") AddWindows(one.Windows, selected.Select(x => x.Assertion.Id).ToArray(),
                        selected.SelectMany(x => x.Evidence.EvidenceIds).Distinct().ToArray(),selected.Select(x=>x.Assertion),selected.All(x=>x.NoSeparateLastAdmission));
                    continue;
                }
                var rank = applicable.Any(c => c.Tier == "date_range") ? "date_range" : "weekly";
                var selectedCalendars = applicable.Where(c => c.Tier == rank).ToArray();
                foreach (var c in selectedCalendars) Use(c.Evidence);
                if (selectedCalendars.Length == 0 || selectedCalendars.Any(c => c.Evidence.Status != "valid" || c.Payload.Pattern == "unknown") ||
                    selectedCalendars.Select(c => CalendarSignature(c, day)).Distinct().Count() > 1)
                { if (relevantDay || selectedCalendars.Any(c=>c.Windows.Any(w=>w.Weekday==(int)day.DayOfWeek && w.EndMinute>1440 && Instant(w.EndMinute)>request.Arrival))) uncertain = true; reasons.Add("calendar_conflict_or_unknown"); continue; }
                Cover(selectedCalendars.Select(c=>c.Assertion));
                var chosen = selectedCalendars[0];
                var ids = selectedCalendars.Select(c => c.Assertion.Id).ToArray(); var proofIds = selectedCalendars.SelectMany(c => c.Evidence.EvidenceIds).Distinct().ToArray();
                if (chosen.Payload.Pattern == "always_open") AddWindows(new[] { new KgOpeningWindow { StartMinute=0, EndMinute=1440 } }, ids, proofIds,selectedCalendars.Select(c=>c.Assertion),selectedCalendars.All(c=>c.NoSeparateLastAdmission));
                else if (chosen.Payload.Pattern == "weekly") AddWindows(chosen.Windows.Where(w => w.Weekday == (int)day.DayOfWeek).ToArray(), ids, proofIds,selectedCalendars.Select(c=>c.Assertion),selectedCalendars.All(c=>c.NoSeparateLastAdmission));

                (DateTimeOffset Start,DateTimeOffset End) Bounds(IEnumerable<KgAssertion> facts,DateTimeOffset a,DateTimeOffset b)
                {
                    foreach(var fact in facts) { if(fact.ValidFrom.HasValue && Utc(fact.ValidFrom.Value)>a) a=Utc(fact.ValidFrom.Value); if(fact.ValidTo.HasValue && Utc(fact.ValidTo.Value)<b) b=Utc(fact.ValidTo.Value); }
                    return (a,b);
                }
                void Cover(IEnumerable<KgAssertion> facts)
                { var bounds=Bounds(facts,dayStart.Value,dayEnd.Value); if(bounds.End>bounds.Start) dayCoverage.Add(bounds); }
                void AddWindows(KgOpeningWindow[] windows, Guid[] ids, Guid[] proofs,IEnumerable<KgAssertion> facts,bool noSeparateLastAdmission)
                {
                    foreach (var w in windows)
                    {
                        var start = Instant(w.StartMinute); var finish = Instant(w.EndMinute);
                        var lastEntry = w.LastAdmissionMinute.HasValue ? Instant(w.LastAdmissionMinute.Value) : null;
                        if (start == null || finish == null || w.LastAdmissionMinute.HasValue && lastEntry == null)
                        { uncertain = true; reasons.Add("dst_time_unresolved"); continue; }
                        // A closed/custom exception on the next date overrides spillover from a previous overnight window.
                        var nextExceptions = applicable.SelectMany(c => c.Exceptions).Where(x => x.Payload.LocalDate == day.AddDays(1)).ToArray();
                        if (finish > dayEnd && nextExceptions.Length > 0) finish = dayEnd;
                        var bounds=Bounds(facts,start.Value,finish.Value);
                        if (bounds.End > bounds.Start) allWindows.Add(new(bounds.Start, bounds.End, lastEntry, ids, proofs,lastEntry.HasValue || noSeparateLastAdmission));
                    }
                }
            }
        }
        // Each segment must be covered, and entering after last admission is never repaired by merging intervals.
        var ordered = allWindows.OrderBy(w => w.Start).ToArray();
        var eligibleStart = ordered.Where(w => w.Start <= request.Arrival && w.End > request.Arrival &&
            (!w.LastAdmission.HasValue || request.Arrival <= w.LastAdmission)).ToArray();
        var coveredUntil = eligibleStart.Length == 0 ? request.Arrival : eligibleStart.Max(w => w.End);
        if (eligibleStart.Length > 0)
            foreach (var w in ordered.Where(w => w.Start > request.Arrival))
                if (w.Start <= coveredUntil && w.End > coveredUntil) coveredUntil = w.End;
        var fits = eligibleStart.Length > 0 && coveredUntil >= end;
        if(fits && !eligibleStart.Any(w=>w.AdmissionCutoffKnown)) { uncertain=true; reasons.Add("last_admission_unknown"); }
        var knownUntil=request.Arrival;
        foreach(var piece in dayCoverage.OrderBy(x=>x.Start)) if(piece.Start<=knownUntil && piece.End>knownUntil) knownUntil=piece.End;
        if(knownUntil<end) { uncertain=true; reasons.Add("coverage_unknown"); }
        var hoursState = uncertain ? "unknown" : fits ? "valid" : "invalid";
        if (!fits && !uncertain) reasons.Add(ordered.Any(w => w.Start <= request.Arrival && w.End > request.Arrival &&
            w.LastAdmission.HasValue && request.Arrival > w.LastAdmission) ? "after_last_admission" : "visit_outside_opening_window");
        if (!active) reasons.Add("entity_inactive");
        var state = !active || new[] { hoursState, admissionState, operationState }.Contains("invalid") ? "invalid" :
            new[] { hoursState, admissionState, operationState }.All(s => s == "valid") ? "valid" : "unknown";
        return new(state, hoursState, admissionState, operationState, reasons.Distinct().ToArray(), ordered.Where(w=>w.End>request.Arrival && w.Start<end).ToArray(),
            usedAssertions.Order().ToArray(), usedEvidence.Order().ToArray());
    }
    private static DateTimeOffset Utc(DateTime date) => new(DateTime.SpecifyKind(date,DateTimeKind.Utc));
    private static string ExceptionSignature(KgCalendarExceptionClaim c) => c.Payload.ExceptionKind + ":" + Slots(c.Windows);
    private static string CalendarSignature(KgCalendarClaim c, DateOnly day) => c.Payload.Pattern + ":" +
        Slots(c.Windows.Where(w => w.Weekday == (int)day.DayOfWeek));
    private static string Slots(IEnumerable<KgOpeningWindow> windows) => string.Join(";", windows.OrderBy(w => w.StartMinute)
        .Select(w => $"{w.StartMinute}-{w.EndMinute}-{w.LastAdmissionMinute}"));
}
