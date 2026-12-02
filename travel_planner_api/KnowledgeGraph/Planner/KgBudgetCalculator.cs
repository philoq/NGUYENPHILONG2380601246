namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgBudgetCoverage(string Category,string State);
public sealed record KgBudgetAssignment(string OccurrenceKey,string Category);
public sealed record KgIncludedUse(string PackageOccurrenceKey,string ComponentOccurrenceKey);
public sealed record KgBudgetRequest(KgPriceCalculationRequest Pricing,KgBudgetCoverage[] Coverage,
    KgBudgetAssignment[] Assignments,KgIncludedUse[]? IncludedUses=null);
public sealed record KgBudgetIssue(string Code,string? OccurrenceKey=null,string? Category=null,string? ItemKey=null);
public sealed record KgBudgetLine(string OccurrenceKey,DateOnly UseDate,string? GuestKey,string Disposition,
    KgPriceSlice Price,string? IncludedBy=null)
{
    public decimal? ChargedLower=>Disposition is "included" or "not_selected"?0:Price.Cost.LowerAmount;
    public decimal? ChargedUpper=>Disposition is "included" or "not_selected"?0:Price.Cost.UpperAmount;
}
public sealed record KgCurrencySubtotal(string CurrencyCode,decimal? Exact,decimal? RangeLower,decimal? RangeUpper,
    decimal? FromLower,decimal? Estimate,decimal? PricedBaseLower,decimal? PricedBaseUpper,decimal? MandatoryLower);
public sealed record KgBudgetSummary(string Status,string Scope,KgCurrencySubtotal[] Subtotals,KgBudgetLine[] Lines,
    KgBudgetIssue[] Missing,KgBudgetCoverage[] Coverage,DateTimeOffset CalculatedAt,
    string RuleVersion="kg43-budget-v1",string AmountScope="priced_base_subtotals",bool HasUnresolvedOverlap=false);
public sealed record KgBudgetInspection(KgBudgetSummary Budget,KgPriceReference[] References,
    string Notice="Kết luận chỉ áp dụng danh sách khoản và phạm vi đã khai báo; không bảo đảm tồn phòng/vé hoặc toàn bộ chi phí chuyến đi.");

public static class KgBudgetCalculator
{
    public static readonly string[] Categories={"visits","meals","lodging","local_transport","intercity_transport","extras"};
    public static void Validate(KgBudgetRequest request)
    {
        if(request.Pricing==null) throw new ArgumentException("Thiếu yêu cầu tính giá.");
        KgPriceCalculator.Validate(request.Pricing);
        var requirements=request.Pricing.Trip.Requirements;
        if(request.Coverage==null || request.Coverage.Length>6 || request.Coverage.Any(c=>c==null || !Categories.Contains(c.Category) || c.State is not ("included" or "excluded" or "unknown")) ||
            request.Coverage.Select(c=>c.Category).Distinct().Count()!=request.Coverage.Length ||
            request.Assignments==null || request.Assignments.Length!=requirements.Length ||
            request.Assignments.Any(a=>a==null || !requirements.Any(r=>r.OccurrenceKey==a.OccurrenceKey) || !Categories.Contains(a.Category)) ||
            request.Assignments.Select(a=>a.OccurrenceKey).Distinct().Count()!=request.Assignments.Length ||
            (request.IncludedUses?.Length??0)>20 || request.IncludedUses?.Any(u=>u==null || u.PackageOccurrenceKey==u.ComponentOccurrenceKey ||
                !requirements.Any(r=>r.OccurrenceKey==u.PackageOccurrenceKey) || !requirements.Any(r=>r.OccurrenceKey==u.ComponentOccurrenceKey))==true ||
            request.IncludedUses?.Select(u=>u.ComponentOccurrenceKey).Distinct().Count()!=request.IncludedUses?.Length)
            throw new ArgumentException("Phạm vi, phân loại khoản hoặc liên kết sử dụng combo không hợp lệ.");
        if(request.Assignments.Any(a=>request.Coverage.Any(c=>c.Category==a.Category && c.State=="excluded") &&
            requirements.Single(r=>r.OccurrenceKey==a.OccurrenceKey).Requirement!="optional_unselected"))
            throw new ArgumentException("Khoản được chọn không thể thuộc hạng mục đã loại khỏi phạm vi.");
    }

    public static KgBudgetSummary Calculate(KgBudgetRequest request,KgPriceCalculationResult calculation,KgPriceClaim[] claims)
    {
        Validate(request); var trip=request.Pricing.Trip;
        var requirements=trip.Requirements.ToDictionary(r=>r.OccurrenceKey);
        var rows=calculation.Items.SelectMany(i=>i.Slices.Select(s=>new KgBudgetLine(i.OccurrenceKey,s.UseDate,s.GuestKey,
            requirements[i.OccurrenceKey].Requirement=="optional_unselected"?"not_selected":"charged",s))).ToArray();
        var missing=new List<KgBudgetIssue>(); var uncertainOverlap=new HashSet<int>();
        var coverage=Categories.Select(category=>request.Coverage.SingleOrDefault(c=>c.Category==category)??new(category,"unknown")).ToArray();
        foreach(var c in coverage)
        {
            if(c.State=="unknown") missing.Add(new("category_scope_unknown",Category:c.Category));
            if(c.State=="included" && !request.Assignments.Any(a=>a.Category==c.Category && requirements[a.OccurrenceKey].Requirement!="optional_unselected"))
                missing.Add(new("category_has_no_cost_requirements",Category:c.Category));
        }
        if(trip.RequirementsState!="complete") missing.Add(new("requirements_incomplete"));
        var proposals=new List<(int Component,int Package,int Units,int Available)>();
        var uses=request.IncludedUses??Array.Empty<KgIncludedUse>();
        for(var i=0;i<rows.Length;i++)
        {
            var component=rows[i]; var requirement=requirements[component.OccurrenceKey];
            if(component.Disposition!="charged") continue;
            var explicitUse=uses.SingleOrDefault(u=>u.ComponentOccurrenceKey==component.OccurrenceKey);
            var potential=new List<(int Index,KgPriceClaim Claim,KgPriceComponent Part)>();
            var broadOverlap=false;
            for(var j=0;j<rows.Length;j++)
            {
                var package=rows[j];
                if(i==j || package.Disposition!="charged" || package.OccurrenceKey==component.OccurrenceKey ||
                    package.UseDate!=component.UseDate ||
                    requirements[package.OccurrenceKey].ScopeEntityId!=requirement.ScopeEntityId || package.Price.Cost.Status!="valid") continue;
                var offers=claims.Where(c=>package.Price.OfferIds.Contains(c.Price.EntityId)).ToArray();
                if(offers.Length==0 || offers.Any(c=>c.Terms.ComponentsState!="complete" || !c.Terms.ItemKey.StartsWith("package:",StringComparison.Ordinal))) continue;
                var parts=offers.Select(c=>c.Components.SingleOrDefault(p=>p.ComponentKey==requirement.ItemKey && p.Role=="included")).ToArray();
                if(parts.Any(p=>p==null) || parts.Select(p=>p!.Quantity).Distinct().Count()!=1) continue;
                if(explicitUse==null && package.GuestKey==component.GuestKey && package.Price.Cost.Quantity is {} packageQuantity)
                {
                    var reserved=rows.Where(r=>r.Price.Cost.Status=="valid" && r.UseDate==component.UseDate && r.GuestKey==component.GuestKey &&
                        requirements[r.OccurrenceKey].ScopeEntityId==requirement.ScopeEntityId && requirements[r.OccurrenceKey].ItemKey==requirement.ItemKey &&
                        uses.Any(u=>u.PackageOccurrenceKey==package.OccurrenceKey && u.ComponentOccurrenceKey==r.OccurrenceKey) &&
                        claims.Where(c=>r.Price.OfferIds.Contains(c.Price.EntityId)).Any() &&
                        claims.Where(c=>r.Price.OfferIds.Contains(c.Price.EntityId)).All(c=>c.Price.ChargeUnit==offers[0].Price.ChargeUnit))
                        .Sum(r=>r.Price.Cost.Quantity??0);
                    if(reserved>=packageQuantity*parts[0]!.Quantity) continue;
                }
                broadOverlap=true;
                if(package.GuestKey!=component.GuestKey) continue;
                potential.Add((j,offers[0],parts[0]!));
            }
            if(explicitUse!=null) potential=potential.Where(p=>rows[p.Index].OccurrenceKey==explicitUse.PackageOccurrenceKey).ToList();
            if(potential.Count==0)
            {
                if(explicitUse!=null || broadOverlap)
                { missing.Add(new(explicitUse!=null?"bundle_link_not_proven":"bundle_unit_or_allocation_unknown",component.OccurrenceKey)); uncertainOverlap.Add(i); }
                continue;
            }
            var packageIndex=potential[0].Index;
            var repeatedUses=rows.Count(r=>r.Disposition=="charged" && r.UseDate==component.UseDate && r.GuestKey==component.GuestKey &&
                requirements[r.OccurrenceKey].ScopeEntityId==requirement.ScopeEntityId && requirements[r.OccurrenceKey].ItemKey==requirement.ItemKey);
            if(potential.Count!=1 || explicitUse==null && repeatedUses!=1)
            { missing.Add(new("bundle_usage_ambiguous",component.OccurrenceKey)); uncertainOverlap.Add(i); continue; }
            var choice=potential[0]; var packageRow=rows[packageIndex];
            var componentOffers=claims.Where(c=>component.Price.OfferIds.Contains(c.Price.EntityId)).ToArray();
            if(component.Price.Cost.Status!="valid" || !component.Price.Cost.Quantity.HasValue || componentOffers.Length==0 ||
                componentOffers.Any(c=>c.Price.ChargeUnit!=choice.Claim.Price.ChargeUnit) || !packageRow.Price.Cost.Quantity.HasValue)
            { missing.Add(new("bundle_unit_or_allocation_unknown",component.OccurrenceKey)); uncertainOverlap.Add(i); continue; }
            var available=(int)packageRow.Price.Cost.Quantity.Value*choice.Part.Quantity;
            var units=(int)component.Price.Cost.Quantity.Value;
            if(units>available) { missing.Add(new("bundle_partial_coverage",component.OccurrenceKey)); uncertainOverlap.Add(i); continue; }
            proposals.Add((i,packageIndex,units,available));
        }
        foreach(var group in proposals.GroupBy(p=>(p.Package,requirements[rows[p.Component].OccurrenceKey].ItemKey)))
        {
            if(group.Sum(p=>(long)p.Units)>group.First().Available)
            {
                foreach(var p in group) { missing.Add(new("bundle_capacity_exceeded",rows[p.Component].OccurrenceKey)); uncertainOverlap.Add(p.Component); }
                continue;
            }
            foreach(var p in group) rows[p.Component]=rows[p.Component] with { Disposition="included",IncludedBy=rows[p.Package].OccurrenceKey };
        }
        var demands=new Dictionary<(Guid Scope,string Key,DateOnly Day,string? Guest,string Unit),decimal>();
        KgPriceClaim? Offer(KgBudgetLine row)=>claims.FirstOrDefault(c=>row.Price.OfferIds.Contains(c.Price.EntityId));
        foreach(var row in rows.Where(r=>r.Disposition=="charged" && r.Price.Cost.Status=="valid"))
        {
            var offer=Offer(row); if(offer==null) continue;
            foreach(var part in offer.Components.Where(p=>p.Role=="required_extra"))
            {
                var key=(offer.Terms.ScopeEntityId,part.ComponentKey,row.UseDate,row.GuestKey,offer.Price.ChargeUnit);
                demands[key]=demands.GetValueOrDefault(key)+(row.Price.Cost.Quantity??0)*part.Quantity;
            }
        }
        bool ExtrasAccounted(KgBudgetLine row)
        {
            var offer=Offer(row); if(offer==null || row.Price.Cost.Status!="valid") return false;
            var complete=true;
            foreach(var part in offer.Components.Where(p=>p.Role=="required_extra"))
            {
                var key=(offer.Terms.ScopeEntityId,part.ComponentKey,row.UseDate,row.GuestKey,offer.Price.ChargeUnit);
                var available=rows.Where(r=>r.Disposition!="not_selected" && r.Price.Cost.Status=="valid" && r.UseDate==row.UseDate && r.GuestKey==row.GuestKey &&
                    Offer(r) is {} o && o.Terms.ScopeEntityId==offer.Terms.ScopeEntityId && o.Terms.ItemKey==part.ComponentKey && o.Price.ChargeUnit==offer.Price.ChargeUnit)
                    .Sum(r=>r.Price.Cost.Quantity??0);
                if(!demands.TryGetValue(key,out var needed) || available<needed)
                { complete=false; missing.Add(new("mandatory_extra_unpriced_or_insufficient",row.OccurrenceKey,ItemKey:part.ComponentKey)); }
            }
            return complete;
        }
        foreach(var row in rows.Where(r=>r.Disposition=="charged"))
        {
            if(row.Price.Cost.Status is not ("valid" or "estimate")) missing.Add(new("price_unresolved",row.OccurrenceKey));
            if(row.Price.Cost.Status=="estimate") missing.Add(new("planning_estimate_only",row.OccurrenceKey));
            foreach(var warning in row.Price.Warnings)
                if(warning!="required_extras_not_added" || !ExtrasAccounted(row)) missing.Add(new(warning,row.OccurrenceKey));
            if(row.Price.Cost.PriceKind=="from") missing.Add(new("upper_price_unknown",row.OccurrenceKey));
            if(requirements[row.OccurrenceKey].Requirement=="unknown") missing.Add(new("mandatory_scope_unknown",row.OccurrenceKey));
        }
        foreach(var row in rows.Where(r=>r.Disposition=="included" && r.Price.Warnings.Any(w=>w is "required_extras_not_added" or "fees_incomplete" or "components_incomplete")))
            missing.Add(new("included_service_extras_unresolved",row.OccurrenceKey));
        var alternatives=rows.SelectMany((row,index)=>claims.Where(c=>row.Disposition=="charged" && row.Price.OfferIds.Contains(c.Price.EntityId) && c.Terms.AlternativeKey!=null)
            .Select(c=>new { Row=row,Index=index,Claim=c })).GroupBy(x=>(x.Claim.Terms.ScopeEntityId,x.Claim.Terms.AlternativeKey,x.Row.UseDate,x.Row.GuestKey));
        foreach(var group in alternatives.Where(g=>g.Select(x=>x.Claim.Terms.ItemKey).Distinct().Count()>1))
            foreach(var x in group) { missing.Add(new("alternative_choice_required",x.Row.OccurrenceKey)); uncertainOverlap.Add(x.Index); }
        var totals=new List<KgCurrencySubtotal>();
        foreach(var currency in rows.Where(r=>r.Disposition=="charged" && r.Price.Cost.Status is "valid" or "estimate")
            .Select(r=>r.Price.Cost.CurrencyCode).Distinct().OrderBy(c=>c))
        {
            var selected=rows.Select((r,i)=>(Row:r,Index:i)).Where(x=>x.Row.Disposition=="charged" && x.Row.Price.Cost.CurrencyCode==currency).ToArray();
            var known=selected.Where(x=>x.Row.Price.Cost.Status=="valid").ToArray();
            decimal? Sum(IEnumerable<decimal?> values)
            {
                try { var sum=values.Sum(v=>v??0); if(sum>=10000000000000000m) throw new OverflowException(); return sum; }
                catch(OverflowException) { missing.Add(new("subtotal_out_of_range")); return null; }
            }
            var exact=Sum(known.Where(x=>x.Row.Price.Cost.PriceKind=="exact").Select(x=>x.Row.Price.Cost.LowerAmount));
            var ranges=known.Where(x=>x.Row.Price.Cost.PriceKind=="range").ToArray();
            var from=Sum(known.Where(x=>x.Row.Price.Cost.PriceKind=="from").Select(x=>x.Row.Price.Cost.LowerAmount));
            var lower=Sum(known.Select(x=>x.Row.Price.Cost.LowerAmount));
            var upper=known.Any(x=>x.Row.Price.Cost.UpperAmount==null)?null:Sum(known.Select(x=>x.Row.Price.Cost.UpperAmount));
            var mandatory=Sum(known.Where(x=>requirements[x.Row.OccurrenceKey].Requirement=="mandatory" && !uncertainOverlap.Contains(x.Index) &&
                claims.Where(c=>x.Row.Price.OfferIds.Contains(c.Price.EntityId)).Any() &&
                claims.Where(c=>x.Row.Price.OfferIds.Contains(c.Price.EntityId)).All(c=>c.Price.Mandatory==true)).Select(x=>x.Row.Price.Cost.LowerAmount));
            totals.Add(new(currency,exact,Sum(ranges.Select(x=>x.Row.Price.Cost.LowerAmount)),Sum(ranges.Select(x=>x.Row.Price.Cost.UpperAmount)),from,
                Sum(selected.Where(x=>x.Row.Price.Cost.Status=="estimate").Select(x=>x.Row.Price.Cost.LowerAmount)),lower,upper,mandatory));
        }
        string status="unknown";
        if(trip.Budget==null) missing.Add(new("budget_not_provided"));
        else if(trip.BudgetCurrency!="VND") missing.Add(new("budget_currency_not_supported"));
        else
        {
            var vnd=totals.SingleOrDefault(t=>t.CurrencyCode=="VND");
            if(vnd?.MandatoryLower>trip.Budget) status="exceeds";
            else
            {
                if(totals.Any(t=>t.CurrencyCode!="VND")) missing.Add(new("currency_conversion_required"));
                if(missing.Count==0 && vnd?.PricedBaseUpper is {} maximum && maximum<=trip.Budget) status="within";
                else if(missing.Count==0) missing.Add(new("budget_range_not_within"));
            }
        }
        return new(status,"declared_requirements",totals.ToArray(),rows,missing.Distinct().ToArray(),coverage,DateTimeOffset.UtcNow,HasUnresolvedOverlap:uncertainOverlap.Count>0);
    }
}
