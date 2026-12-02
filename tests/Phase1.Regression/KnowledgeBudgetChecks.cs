using TravelPlannerAPI.KnowledgeGraph;

internal static class KnowledgeBudgetChecks
{
    private static readonly Guid Scope=Guid.NewGuid();
    private static readonly DateOnly Day=new(2026,11,1);
    private static KgPriceClaim Price(string key,decimal amount=100,string kind="exact",string currency="VND")
    {
        var node=Guid.NewGuid(); var fact=new KgAssertion { SubjectId=Scope,ObjectId=node,PredicateCode="PRICED_BY",ContractVersion="1.2.0",
            ValidFrom=new DateTime(2026,10,1,0,0,0,DateTimeKind.Utc),ValidTo=new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc) };
        return new(fact,new() { EntityId=node,Item=key,Amount=amount,PriceKind=kind,UpperAmount=kind=="range"?amount+100:null,
            CurrencyCode=currency,ChargeUnit="per_person",ParticipantCategory="all",Tax="included",Mandatory=true,Inclusions="Fixture",Basis=kind=="estimate"?"planning_estimate":"listed" },
            new() { EntityId=node,ScopeEntityId=Scope,ItemKey=key,ServiceScope="visiting",QuantityBasis="person",EligibilityState="unrestricted",FeesState="complete",ComponentsState="complete",UseFrom=Day,UseUntil=Day.AddDays(2) },
            Array.Empty<KgPriceComponent>(),Array.Empty<KgPriceRuleClaim>(),new Dictionary<DateOnly,KgOperationalCheck> { [Day]=new("valid",Array.Empty<string>(),new[]{fact.Id},new[]{Guid.NewGuid()}) });
    }
    private static KgBudgetRequest Request(params (string Occurrence,string Key)[] items)
    {
        var trip=new KgPricingRequest(Day,"Asia/Ho_Chi_Minh",new[]{new KgPricingGuest("a",30,170)},
            items.Select(x=>new KgCostRequirement(x.Occurrence,Scope,x.Key,"mandatory")).ToArray(),"complete",Budget:1000);
        return new(new(trip),KgBudgetCalculator.Categories.Select(c=>new KgBudgetCoverage(c,c=="visits"?"included":"excluded")).ToArray(),
            items.Select(x=>new KgBudgetAssignment(x.Occurrence,"visits")).ToArray());
    }
    private static KgBudgetSummary Eval(KgBudgetRequest r,params KgPriceClaim[] claims)=>KgBudgetCalculator.Calculate(r,
        KgPriceCalculator.Calculate(r.Pricing,claims,new Dictionary<Guid,bool>{{Scope,true}}),claims);
    private static bool Has(KgBudgetSummary s,string code)=>s.Missing.Any(m=>m.Code==code);
    public static void Run()
    {
        var request=Request(("entry1","service:entry"));
        var exact=Eval(request,Price("service:entry"));
        Check(exact.Status=="within" && exact.Scope=="declared_requirements" && exact.Subtotals[0].Exact==100,"within only declared complete scope");
        Check(Eval(request,Price("service:entry",1001)).Status=="exceeds","known mandatory lower exceeds budget");
        Check(Eval(request,Price("service:entry",1000)).Status=="within","budget equality inclusive");
        var noPrice=Eval(request); Check(noPrice.Status=="unknown" && noPrice.Lines[0].ChargedLower==null,"missing price not free");
        Check(Eval(request,Price("service:entry",0)).Status=="within","sourced zero allowed");
        var range=Eval(request,Price("service:entry",950,"range")); Check(range.Status=="unknown" && range.Subtotals[0].RangeUpper==1050,"range straddling budget");
        Check(Eval(request,Price("service:entry",500,"range")).Status=="within","finite upper within budget");
        Check(Eval(request,Price("service:entry",100,"from")).Status=="unknown","from cannot establish upper bound");
        Check(Eval(request,Price("service:entry",1001,"from")).Status=="exceeds","from mandatory lower can exceed");
        var estimate=Eval(request,Price("service:entry",2000,"estimate")); Check(estimate.Status=="unknown" && estimate.Subtotals[0].Estimate==2000 && estimate.Subtotals[0].MandatoryLower==0,"estimate separate from verified lower");
        var incomplete=request with { Pricing=request.Pricing with { Trip=request.Pricing.Trip with { RequirementsState="unknown" } } };
        Check(Eval(incomplete,Price("service:entry")).Status=="unknown","incomplete requirements cannot be within");
        Check(Eval(incomplete,Price("service:entry",1001)).Status=="exceeds","missing costs do not erase proven overrun");
        Check(Eval(request with { Coverage=Array.Empty<KgBudgetCoverage>() },Price("service:entry")).Status=="unknown","only meal/visit amounts cannot prove whole scope");
        var mixed=Request(("entry1","service:entry"),("food1","service:food"));
        var currencies=Eval(mixed,Price("service:entry"),Price("service:food",20,currency:"USD"));
        Check(currencies.Status=="unknown" && currencies.Subtotals.Length==2 && Has(currencies,"currency_conversion_required"),"no mixed-currency sum");
        Check(Eval(mixed,Price("service:entry",1001),Price("service:food",20,currency:"USD")).Status=="exceeds","known VND mandatory overrun despite other currency");
        var tax=Price("service:entry"); tax.Price.Tax="unknown";
        Check(Has(Eval(request,tax),"tax_unknown"),"unknown tax blocks within");
        var fees=Price("service:entry"); fees.Terms.FeesState="unknown";
        Check(Has(Eval(request,fees),"fees_incomplete"),"unknown fees block within");
        var optional=request with { Pricing=request.Pricing with { Trip=request.Pricing.Trip with { Requirements=new[]{request.Pricing.Trip.Requirements[0] with { Requirement="optional_unselected" }} } } };
        Check(Eval(optional,Price("service:entry",2000)).Lines[0].ChargedLower==0,"unselected optional not charged");

        var package=Price("package:combo",800);
        package.Terms.ComponentCount=1;
        package=package with { Components=new[]{new KgPriceComponent { PriceEntityId=package.Price.EntityId,ComponentKey="service:entry",Role="included" }} };
        var bundle=Request(("combo1","package:combo"),("entry1","service:entry"));
        var covered=Eval(bundle,package,Price("service:entry",300));
        Check(covered.Status=="within" && covered.Subtotals[0].PricedBaseLower==800 && covered.Lines.Single(l=>l.OccurrenceKey=="entry1").ChargedLower==0,"unique sourced combo inclusion removes duplicate");
        Check(covered.Lines.Single(l=>l.OccurrenceKey=="entry1").IncludedBy=="combo1","deduplication auditable");
        var twice=Request(("combo1","package:combo"),("entry1","service:entry"),("entry2","service:entry"));
        Check(Eval(twice,package,Price("service:entry",300)).Status=="unknown","repeated same-day use needs allocation, not arbitrary deletion");
        var allocated=twice with { IncludedUses=new[]{new KgIncludedUse("combo1","entry1")} };
        var twoVisits=Eval(allocated,package,Price("service:entry",300));
        Check(twoVisits.Status=="exceeds" && twoVisits.Subtotals[0].PricedBaseLower==1100 && twoVisits.Lines.Single(l=>l.OccurrenceKey=="entry2").Disposition=="charged","second visit remains charged");
        Check(Eval(twice with { IncludedUses=new[]{new KgIncludedUse("combo1","entry1"),new KgIncludedUse("combo1","entry2")} },package,Price("service:entry",300)).Status=="unknown","inclusion capacity cannot be reused twice");
        var extras=Price("package:extra",800); extras.Terms.ComponentCount=1;
        extras=extras with { Components=new[]{new KgPriceComponent { PriceEntityId=extras.Price.EntityId,ComponentKey="service:entry",Role="required_extra" }} };
        var extra=Eval(Request(("combo1","package:extra"),("entry1","service:entry")),extras,Price("service:entry",300));
        Check(extra.Lines.All(l=>l.Disposition=="charged"),"required extra never treated as included");
        var extrasPaid=Request(("combo1","package:extra"),("entry1","service:entry"));
        extrasPaid=extrasPaid with { Pricing=extrasPaid.Pricing with { Trip=extrasPaid.Pricing.Trip with { Budget=2000 } } };
        Check(Eval(extrasPaid,extras,Price("service:entry",300)).Status=="within","mandatory extra explicitly priced and counted");
        Check(Has(Eval(Request(("combo1","package:extra")),extras),"mandatory_extra_unpriced_or_insufficient"),"missing mandatory service identified by key");
        var altA=Price("service:a",600); var altB=Price("service:b",600); altA.Terms.AlternativeKey="choice"; altB.Terms.AlternativeKey="choice";
        Check(Eval(Request(("a1","service:a"),("b1","service:b")),altA,altB).Status=="unknown","mutually exclusive alternatives cannot cause false overrun");
        var overflow=Eval(mixed,Price("service:entry",6000000000000000m),Price("service:food",6000000000000000m));
        Check(overflow.Status=="unknown" && Has(overflow,"subtotal_out_of_range"),"subtotal overflow remains explicit");
        Check(Eval(request with { Pricing=request.Pricing with { Trip=request.Pricing.Trip with { Budget=null } } },Price("service:entry")).Status=="unknown","no budget supplied");
        try { KgBudgetCalculator.Validate(request with { Assignments=Array.Empty<KgBudgetAssignment>() }); throw new Exception("missing assignments accepted"); } catch(ArgumentException) { }
        Console.WriteLine("PASS: KG-4.3.3 declared coverage, mandatory bounds, currencies, estimates, missing fees, combo allocation, alternatives and overflow.");
    }
    private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
}
