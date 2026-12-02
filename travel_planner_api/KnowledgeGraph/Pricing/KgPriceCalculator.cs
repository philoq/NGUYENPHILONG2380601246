using System.Globalization;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgPricingItemOptions(string OccurrenceKey,string ServiceScope="visiting",string? ChargeUnit=null);
public sealed record KgPriceCalculationRequest(KgPricingRequest Trip,KgPricingItemOptions[]? Options=null);
public sealed record KgPriceRuleClaim(KgEligibilityRule Rule,IReadOnlyDictionary<DateOnly,KgOperationalCheck> Checks);
public sealed record KgPriceClaim(KgAssertion Assertion,KgPriceOffer Price,KgPriceTerms Terms,
    KgPriceComponent[] Components,KgPriceRuleClaim[] Rules,IReadOnlyDictionary<DateOnly,KgOperationalCheck> Checks);
public sealed record KgPriceSlice(DateOnly UseDate,string? GuestKey,KgCostLine Cost,Guid[] OfferIds,string Tax,
    string FeesState,string ComponentsState,string[] Warnings,string AmountScope="offer_base");
public sealed record KgPricedItem(string OccurrenceKey,string Status,KgPriceSlice[] Slices);
public sealed record KgPriceCalculationResult(KgPricedItem[] Items,DateTimeOffset CalculatedAt,
    string RuleVersion="kg43-item-v1",string BudgetStatus="not_evaluated");

// Pure deterministic calculation. No retrieval, LLM prices, currency conversion or trip aggregation.
public static class KgPriceCalculator
{
    public static void Validate(KgPriceCalculationRequest input)
    {
        if(input.Trip==null) throw new ArgumentException("Thiếu thông tin chuyến đi.");
        KgPricingContract.Validate(input.Trip);
        var r=input.Trip;
        if(r.UseDate.Year is <1901 or >2098 || r.CheckIn?.Year is <1901 or >2098 || r.CheckOut?.Year is <1901 or >2098 ||
            r.Requirements.Length>20 || r.Guests.Length>100 || r.CheckIn.HasValue && r.CheckOut!.Value.DayNumber-r.CheckIn.Value.DayNumber>31 ||
            (input.Options?.Length??0)>20 || input.Options?.Any(o=>o==null || !r.Requirements.Any(x=>x.OccurrenceKey==o.OccurrenceKey) ||
                !KgPricingContract.Key(o.ServiceScope) || o.ChargeUnit!=null && o.ChargeUnit is not ("per_person" or "per_group" or "per_room_per_night" or "per_vehicle" or "per_trip"))==true ||
            input.Options?.Select(o=>o.OccurrenceKey).Distinct().Count()!=input.Options?.Length)
            throw new ArgumentException("Kiểm tra tối đa 20 khoản, 100 khách, 31 đêm; tùy chọn phải khớp từng khoản và đơn vị thu.");
    }
    public static DateOnly[] Dates(KgPricingRequest r)=>new[]{r.UseDate}.Concat(r.CheckIn.HasValue ?
        Enumerable.Range(0,r.CheckOut!.Value.DayNumber-r.CheckIn.Value.DayNumber).Select(i=>r.CheckIn.Value.AddDays(i)) : Array.Empty<DateOnly>()).Distinct().ToArray();

    public static KgPriceCalculationResult Calculate(KgPriceCalculationRequest input,KgPriceClaim[] claims,IReadOnlyDictionary<Guid,bool> active)
    {
        Validate(input); var r=input.Trip;
        var items=r.Requirements.Select(requirement=>CalculateItem(requirement)).ToArray();
        return new(items,DateTimeOffset.UtcNow);

        KgPricedItem CalculateItem(KgCostRequirement item)
        {
            var o=input.Options?.SingleOrDefault(x=>x.OccurrenceKey==item.OccurrenceKey) ?? new(item.OccurrenceKey);
            KgPriceSlice Empty(string reason,string status="unknown",DateOnly? date=null,string? guest=null,KgPriceClaim[]? candidates=null)=>
                Unknown(item,date??r.UseDate,guest,reason,status,candidates??Array.Empty<KgPriceClaim>());
            KgPricedItem Single(string reason,string status="unknown")=>new(item.OccurrenceKey,status,new[]{Empty(reason,status)});
            if(!active.GetValueOrDefault(item.ScopeEntityId)) return Single("catalog_inactive_or_unpublished","invalid");
            if(item.Requirement=="optional_unselected") return Single("optional_not_selected","not_applicable");
            var candidates=claims.Where(c=>c.Terms.ScopeEntityId==item.ScopeEntityId && c.Terms.ItemKey==item.ItemKey &&
                c.Terms.ServiceScope==o.ServiceScope && (o.ChargeUnit==null || c.Price.ChargeUnit==o.ChargeUnit)).ToArray();
            // Filter only explicit date/channel mismatches; uncertain evidence remains visible to selection.
            var relevant=candidates.Where(c=>(c.Price.ChargeUnit=="per_room_per_night"?Dates(r):new[]{r.UseDate}).Any(d=>ScopeMatch(c,r,d)!="no")).ToArray();
            if(relevant.Length==0) return Single("no_applicable_price");
            var units=relevant.Select(c=>c.Price.ChargeUnit).Distinct().ToArray();
            if(units.Length!=1) return new(item.OccurrenceKey,"unknown",new[]{Empty("charge_unit_choice_required",candidates:relevant)});
            var unit=units[0];
            if(unit=="per_room_per_night" && (!r.CheckIn.HasValue || !r.Rooms.HasValue)) return Single("rooms_and_dates_required");
            if(unit=="per_person" && item.Quantity.HasValue && item.Quantity!=r.Guests.Length ||
                unit=="per_room_per_night" && item.Quantity.HasValue && item.Quantity!=r.Rooms) return Single("quantity_conflict");
            if(unit is "per_group" or "per_vehicle" or "per_trip" && !item.Quantity.HasValue) return Single("quantity_required");
            if(unit=="per_group" && item.Quantity>1) return Single("group_allocation_required");
            var dates=unit=="per_room_per_night" ? Enumerable.Range(0,r.CheckOut!.Value.DayNumber-r.CheckIn!.Value.DayNumber).Select(i=>r.CheckIn.Value.AddDays(i)).ToArray() : new[]{r.UseDate};
            var slices=new List<KgPriceSlice>();
            foreach(var date in dates)
                foreach(var guest in unit=="per_person" ? r.Guests.Cast<KgPricingGuest?>() : new KgPricingGuest?[]{null})
                {
                    var evaluations=relevant.Select(c=>(Claim:c,State:Applicable(c,r,item,date,guest))).Where(x=>x.State.Status!="no").ToArray();
                    var usable=evaluations.Where(x=>x.State.Status=="yes").Select(x=>x.Claim).ToArray();
                    if(evaluations.Any(x=>x.State.Status=="unknown"))
                    {
                        var slice=Empty("price_conditions_unresolved",date:date,guest:guest?.Key,candidates:evaluations.Select(x=>x.Claim).ToArray());
                        slices.Add(slice with { Cost=slice.Cost with { Reasons=evaluations.Where(x=>x.State.Status=="unknown").SelectMany(x=>x.State.Reasons).Distinct().ToArray() } }); continue;
                    }
                    if(usable.Length==0) { slices.Add(Empty("no_applicable_price",date:date,guest:guest?.Key,candidates:relevant)); continue; }
                    // A selected channel/unit does not authorize choosing a convenient source or cheapest offer.
                    if(usable.Select(Signature).Distinct().Count()>1)
                    { slices.Add(Empty("conflicting_or_alternative_prices",date:date,guest:guest?.Key,candidates:usable)); continue; }
                    var chosen=usable[0]; var p=chosen.Price; var t=chosen.Terms;
                    decimal quantity=unit=="per_person"?1:unit=="per_room_per_night"?r.Rooms!.Value:item.Quantity!.Value;
                    var lower=Round(p.Amount*quantity,p.CurrencyCode);
                    decimal? upper=p.PriceKind=="from"?null:Round((p.UpperAmount??p.Amount)*quantity,p.CurrencyCode);
                    if(lower>=10000000000000000m || upper>=10000000000000000m)
                    { slices.Add(Empty("amount_out_of_range",date:date,guest:guest?.Key,candidates:usable)); continue; }
                    var warnings=new List<string>();
                    if(p.Tax!="included") warnings.Add(p.Tax=="excluded"?"tax_excluded":"tax_unknown");
                    if(t.FeesState!="complete") warnings.Add("fees_incomplete");
                    if(t.ComponentsState!="complete") warnings.Add("components_incomplete");
                    if(chosen.Components.Any(c=>c.Role=="required_extra")) warnings.Add("required_extras_not_added");
                    if(item.Requirement=="unknown" || p.Mandatory==null) warnings.Add("mandatory_scope_unknown");
                    if(p.PriceKind=="from") warnings.Add("upper_price_unknown");
                    if(p.PriceKind=="estimate") warnings.Add("planning_estimate_not_verified_price");
                    var assertionIds=Ids(usable,date,false); var evidenceIds=Ids(usable,date,true);
                    var amountText=p.PriceKind=="range"?$"[{Number(p.Amount)}, {Number(p.UpperAmount!.Value)}]":p.PriceKind=="from"?$"từ {Number(p.Amount)}":Number(p.Amount);
                    var totalText=upper==null?$"từ {Number(lower)}":upper!=lower?$"[{Number(lower)}, {Number(upper.Value)}]":Number(lower);
                    var formula=$"{Number(quantity)} × {amountText} {p.CurrencyCode} = {totalText} {p.CurrencyCode}";
                    if(unit=="per_room_per_night") formula+=$" (phòng × 1 đêm {date:yyyy-MM-dd})";
                    var cost=new KgCostLine(item.OccurrenceKey,item.ItemKey,p.PriceKind=="estimate"?"estimate":"valid",Array.Empty<string>(),p.CurrencyCode,p.PriceKind,
                        quantity,lower,upper,formula,assertionIds,evidenceIds);
                    slices.Add(new(date,guest?.Key,cost,usable.Select(c=>c.Price.EntityId).Distinct().ToArray(),p.Tax,t.FeesState,t.ComponentsState,warnings.ToArray()));
                }
            var status=slices.Any(s=>s.Cost.Status=="unknown")?"unknown":slices.Any(s=>s.Cost.Status=="estimate")?"estimate":"valid";
            return new(item.OccurrenceKey,status,slices.ToArray());
        }
    }

    private static string ScopeMatch(KgPriceClaim c,KgPricingRequest r,DateOnly date)
    {
        var t=c.Terms;
        var zone=TimeZoneInfo.FindSystemTimeZoneById(r.Timezone);
        var midnight=date.ToDateTime(TimeOnly.MinValue,DateTimeKind.Unspecified);
        if(zone.IsAmbiguousTime(midnight) || zone.IsInvalidTime(midnight) || zone.IsAmbiguousTime(midnight.AddDays(1)) || zone.IsInvalidTime(midnight.AddDays(1))) return "unknown";
        var dayStart=new DateTimeOffset(midnight,zone.GetUtcOffset(midnight));
        var dayEnd=new DateTimeOffset(midnight.AddDays(1),zone.GetUtcOffset(midnight.AddDays(1)));
        if(c.Assertion.ValidTo.HasValue && new DateTimeOffset(DateTime.SpecifyKind(c.Assertion.ValidTo.Value,DateTimeKind.Utc))<=dayStart ||
            c.Assertion.ValidFrom.HasValue && new DateTimeOffset(DateTime.SpecifyKind(c.Assertion.ValidFrom.Value,DateTimeKind.Utc))>=dayEnd) return "no";
        if(t.UseFrom.HasValue && date<t.UseFrom || t.UseUntil.HasValue && date>=t.UseUntil ||
            c.Price.BookingChannel!=null && r.BookingChannel!=null && !string.Equals(c.Price.BookingChannel,r.BookingChannel,StringComparison.OrdinalIgnoreCase) ||
            r.BookingAt.HasValue && (t.BookingFrom.HasValue && r.BookingAt<Utc(t.BookingFrom.Value) || t.BookingUntil.HasValue && r.BookingAt>=Utc(t.BookingUntil.Value))) return "no";
        if(!t.UseFrom.HasValue || !t.UseUntil.HasValue || t.Timezone!=r.Timezone ||
            c.Price.BookingChannel!=null && r.BookingChannel==null ||
            (t.BookingFrom.HasValue || t.BookingUntil.HasValue) && (!r.BookingAt.HasValue || !t.BookingFrom.HasValue || !t.BookingUntil.HasValue) ||
            c.Price.Basis=="quote" && (r.BookingAt==null || c.Price.BookingChannel==null || t.BookingUntil==null)) return "unknown";
        return "yes";
    }
    private static (string Status,string[] Reasons) Applicable(KgPriceClaim c,KgPricingRequest r,KgCostRequirement item,DateOnly date,KgPricingGuest? guest)
    {
        var scope=ScopeMatch(c,r,date); if(scope!="yes") return (scope,new[]{"date_channel_or_timezone_unresolved"});
        if(c.Terms.QuantityBasis=="unknown") return ("unknown",new[]{"quantity_basis_unknown"});
        if(!c.Checks.TryGetValue(date,out var proof) || proof.Status!="valid") return ("unknown",proof?.Reasons??new[]{"price_evidence_unknown"});
        if(c.Terms.EligibilityState=="unknown" || c.Rules.Length!=c.Terms.EligibilityCount || c.Components.Length!=c.Terms.ComponentCount)
            return ("unknown",new[]{"incomplete_price_terms"});
        if(c.Rules.Any(x=>!x.Checks.TryGetValue(date,out var check) || check.Status!="valid")) return ("unknown",new[]{"eligibility_evidence_unknown"});
        if(c.Price.ParticipantCategory=="unknown" || c.Price.ParticipantCategory is "adult" or "child" &&
            !c.Rules.Any(x=>x.Rule.MinAge.HasValue || x.Rule.MaxAge.HasValue || x.Rule.MinHeightCm.HasValue || x.Rule.MaxHeightCm.HasValue))
            return ("unknown",new[]{"participant_category_rule_missing"});
        var unknown=false; var no=false;
        foreach(var rule in c.Rules.Select(x=>x.Rule))
        {
            var people=Bounds(r.Guests.Length,rule.MinPeople,rule.MaxPeople); no|=people=="no";
            foreach(var g in guest==null?r.Guests:new[]{guest})
            {
                var age=Bounds(g.AgeAtUse,rule.MinAge,rule.MaxAge); var height=Bounds(g.HeightCm,rule.MinHeightCm,rule.MaxHeightCm);
                no|=age=="no" || height=="no"; unknown|=age=="unknown" || height=="unknown";
            }
        }
        if(no) return ("no",Array.Empty<string>());
        if(unknown) return ("unknown",new[]{"guest_age_or_height_required"});
        if(c.Price.ChargeUnit is "per_group" or "per_room_per_night" or "per_vehicle")
        {
            if(c.Terms.Capacity==null) return ("unknown",new[]{"capacity_unknown"});
            var count=c.Price.ChargeUnit=="per_room_per_night"?r.Rooms:item.Quantity;
            if(count==null || r.Guests.Length>(long)count*c.Terms.Capacity) return ("no",Array.Empty<string>());
        }
        return ("yes",Array.Empty<string>());
    }
    private static string Bounds(int? n,int? min,int? max)=>min==null && max==null?"yes":n==null?"unknown":n<min || n>max?"no":"yes";
    private static string Signature(KgPriceClaim c)=>System.Text.Json.JsonSerializer.Serialize(new {
        c.Price.Amount,c.Price.UpperAmount,c.Price.CurrencyCode,c.Price.PriceKind,c.Price.Basis,c.Price.ChargeUnit,c.Price.Tax,c.Price.BookingChannel,c.Price.Mandatory,c.Price.ParticipantCategory,
        c.Terms.FeesState,c.Terms.ComponentsState,c.Terms.Capacity,c.Terms.AlternativeKey,
        Rules=c.Rules.Select(x=>new{x.Rule.MinAge,x.Rule.MaxAge,x.Rule.MinHeightCm,x.Rule.MaxHeightCm,x.Rule.MinPeople,x.Rule.MaxPeople}).OrderBy(x=>System.Text.Json.JsonSerializer.Serialize(x)),
        Components=c.Components.OrderBy(x=>x.ComponentKey).Select(x=>new{x.ComponentKey,x.Role,x.Quantity}) });
    private static Guid[] Ids(KgPriceClaim[] claims,DateOnly date,bool evidence)=>claims.SelectMany(c=>new[]{c.Checks.GetValueOrDefault(date)}.Concat(c.Rules.Select(x=>x.Checks.GetValueOrDefault(date))))
        .Where(p=>p!=null).SelectMany(p=>evidence?p!.EvidenceIds:p!.AssertionIds).Distinct().ToArray();
    private static KgPriceSlice Unknown(KgCostRequirement item,DateOnly date,string? guest,string reason,string status,KgPriceClaim[] candidates)=>
        new(date,guest,new(item.OccurrenceKey,item.ItemKey,status,new[]{reason},"","unknown",null,null,null,null,Ids(candidates,date,false),Ids(candidates,date,true)),
            candidates.Select(c=>c.Price.EntityId).Distinct().ToArray(),"unknown","unknown","unknown",Array.Empty<string>());
    private static decimal Round(decimal amount,string currency)=>decimal.Round(amount,currency=="VND"?0:2,MidpointRounding.AwayFromZero);
    private static DateTimeOffset Utc(DateTime value)=>new(DateTime.SpecifyKind(value,DateTimeKind.Utc));
    private static string Number(decimal n)=>n.ToString("0.##",CultureInfo.InvariantCulture);
}
