using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePriceCalculationChecks
{
    private static readonly Guid Scope=Guid.NewGuid();
    private static readonly DateOnly Day=new(2026,11,1);
    private static KgPricingRequest Request()=>new(Day,"Asia/Ho_Chi_Minh",new[]{new KgPricingGuest("a",30,170),new KgPricingGuest("b",10,130)},
        new[]{new KgCostRequirement("visit1",Scope,"service:entry","mandatory")});
    private static Dictionary<DateOnly,KgOperationalCheck> Checks(Guid id)=>Enumerable.Range(0,5).ToDictionary(i=>Day.AddDays(i),i=>
        new KgOperationalCheck("valid",Array.Empty<string>(),new[]{id},new[]{Guid.NewGuid()}));
    private static KgPriceClaim Claim(decimal amount=100000,string unit="per_person",string kind="exact")
    {
        var id=Guid.NewGuid(); var a=new KgAssertion { ObjectId=id,SubjectId=Scope,ContractVersion="1.2.0",PredicateCode="PRICED_BY",
            ValidFrom=new DateTime(2026,10,1,0,0,0,DateTimeKind.Utc),ValidTo=new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc) };
        var p=new KgPriceOffer { EntityId=id,Item="Synthetic",Amount=amount,ChargeUnit=unit,PriceKind=kind,ParticipantCategory="all",Tax="included",Mandatory=true,Inclusions="Synthetic entry" };
        if(kind=="estimate") p.Basis="planning_estimate";
        if(kind=="range") p.UpperAmount=amount+50000;
        var terms=new KgPriceTerms { EntityId=id,ScopeEntityId=Scope,ItemKey="service:entry",ServiceScope="visiting",EligibilityState="unrestricted",
            FeesState="complete",ComponentsState="complete",UseFrom=Day.AddDays(-1),UseUntil=Day.AddDays(5),QuantityBasis=unit switch {
                "per_person"=>"person","per_group"=>"group","per_room_per_night"=>"room_night","per_vehicle"=>"vehicle",_=>"trip" },Capacity=4 };
        return new(a,p,terms,Array.Empty<KgPriceComponent>(),Array.Empty<KgPriceRuleClaim>(),Checks(a.Id));
    }
    private static KgPriceClaim Rule(KgPriceClaim c,int? minAge=null,int? maxAge=null,int? minHeight=null,int? maxHeight=null)
    {
        c.Terms.EligibilityState="rules"; c.Terms.EligibilityCount=1;
        return c with { Rules=new[]{new KgPriceRuleClaim(new() { MinAge=minAge,MaxAge=maxAge,MinHeightCm=minHeight,MaxHeightCm=maxHeight },Checks(Guid.NewGuid()))} };
    }
    private static KgPricedItem Eval(KgPriceClaim[] claims,KgPricingRequest? request=null,KgPricingItemOptions[]? options=null)=>
        KgPriceCalculator.Calculate(new(request??Request(),options),claims,new Dictionary<Guid,bool>{{Scope,true}}).Items.Single();
    public static void Pure()
    {
        var exact=Eval(new[]{Claim()}); Check(exact.Status=="valid" && exact.Slices.Length==2 && exact.Slices.Sum(s=>s.Cost.LowerAmount)==200000,"per person quantity from roster");
        Check(exact.Slices.All(s=>s.Cost.AssertionIds.Length>0 && s.Cost.EvidenceIds.Length>0 && s.Cost.Formula!=null),"formulas and proof IDs preserved");
        var adult=Rule(Claim(100000),minAge:12); adult.Price.ParticipantCategory="adult";
        var child=Rule(Claim(50000),maxAge:11); child.Price.ParticipantCategory="child";
        Check(Eval(new[]{adult,child}).Slices.Sum(s=>s.Cost.LowerAmount)==150000,"adult child source rules, no guessed threshold");
        var missing=Request() with { Guests=new[]{new KgPricingGuest("a")} };
        Check(Eval(new[]{adult,child},missing).Status=="unknown","missing age never assumes adult or child");
        Check(Eval(new[]{Rule(Claim(),minHeight:130,maxHeight:170)}).Status=="valid","inclusive height edges");
        Check(Eval(new[]{Rule(Claim(),minHeight:131)}).Slices.Single(s=>s.GuestKey=="b").Cost.Status=="unknown","ineligible guest is not charged adult fallback");
        var category=Claim(); category.Price.ParticipantCategory="child"; Check(Eval(new[]{category}).Status=="unknown","category label alone not eligibility");
        Check(Eval(new[]{adult,Rule(Claim(90000),minAge:10)}).Status=="unknown","overlapping conflicting conditions");
        Check(Eval(new[]{Claim(),Claim(200000)}).Status=="unknown","conflicting prices are not silently minimized");
        Check(Eval(new[]{Claim(),Claim()}).Status=="valid","equivalent independent sourced offers deduplicate by meaning");
        var stale=Claim(); stale=(stale with { Checks=Checks(stale.Assertion.Id).ToDictionary(x=>x.Key,x=>x.Value with { Status="unknown",Reasons=new[]{"stale_or_future_check"} }) });
        Check(Eval(new[]{stale,Claim()}).Status=="unknown","unresolved competing evidence cannot be hidden");
        var expired=Claim(90000); expired.Assertion.ValidTo=new DateTime(2026,10,30,0,0,0,DateTimeKind.Utc);
        Check(Eval(new[]{expired,Claim()}).Status=="valid","explicit expired assertion does not shadow current applicable price");
        var dated=Claim(); dated.Terms.UseUntil=Day; Check(Eval(new[]{dated}).Status=="unknown","exclusive use date end");
        var unknownDate=Claim(); unknownDate.Terms.UseUntil=null; Check(Eval(new[]{unknownDate}).Status=="unknown","missing effective use date not infinite");
        var online=Claim(); online.Price.BookingChannel="online";
        Check(Eval(new[]{online}).Status=="unknown","channel required");
        Check(Eval(new[]{online},Request() with { BookingChannel="counter" }).Status=="unknown","wrong channel excluded");
        Check(Eval(new[]{online},Request() with { BookingChannel="online" }).Status=="valid","matching channel");
        var quote=Claim(); quote.Price.Basis="quote"; Check(Eval(new[]{quote}).Status=="unknown","quote needs channel and booking validity");
        quote.Price.BookingChannel="online"; quote.Terms.BookingFrom=new(2026,10,1,0,0,0); quote.Terms.BookingUntil=new(2026,11,1,0,0,0);
        Check(Eval(new[]{quote},Request() with { BookingChannel="online",BookingAt=new(2026,11,1,0,0,0,TimeSpan.Zero) }).Status=="unknown","booking until exclusive UTC after EF materialization");
        Check(Eval(new[]{quote},Request() with { BookingChannel="online",BookingAt=new(2026,10,31,23,59,0,TimeSpan.Zero) }).Status=="valid","booking window can precede use date");
        var room=Claim(600000,"per_room_per_night"); var stay=Request() with { Rooms=2,CheckIn=Day,CheckOut=Day.AddDays(2) };
        var nights=Eval(new[]{room},stay); Check(nights.Slices.Length==2 && nights.Slices.Sum(s=>s.Cost.LowerAmount)==2400000,"rooms times nights, not people or trip days");
        var day1=Claim(600000,"per_room_per_night"); day1.Terms.UseUntil=Day.AddDays(1);
        var day2=Claim(800000,"per_room_per_night"); day2.Terms.UseFrom=Day.AddDays(1);
        Check(Eval(new[]{day1,day2},stay).Slices.Sum(s=>s.Cost.LowerAmount)==2800000,"different nightly rates");
        Check(Eval(new[]{day1},stay).Status=="unknown","missing night not zero");
        room.Terms.Capacity=null; Check(Eval(new[]{room},stay).Status=="unknown","room occupancy capacity unknown");
        var group=Request() with { Requirements=new[]{Request().Requirements[0] with { Quantity=1 }} };
        Check(Eval(new[]{Claim(300000,"per_group")},group).Slices.Single().Cost.LowerAmount==300000,"group price not multiplied by participants");
        Check(Eval(new[]{Claim(300000,"per_group")},group with { Requirements=new[]{group.Requirements[0] with { Quantity=2 }} }).Status=="unknown","do not invent group allocation");
        foreach(var unit in new[]{"per_vehicle","per_trip"})
        {
            Check(Eval(new[]{Claim(500000,unit)},group).Slices.Single().Cost.LowerAmount==500000,"explicit vehicle/trip count");
            Check(Eval(new[]{Claim(500000,unit)}).Status=="unknown","missing transport quantity");
        }
        Check(Eval(new[]{Claim(500000,"per_group"),Claim()},group).Status=="unknown","different charging options need selection");
        Check(Eval(new[]{Claim(500000,"per_group"),Claim()},group,new[]{new KgPricingItemOptions("visit1",ChargeUnit:"per_group")}).Status=="valid","explicit unit selection");
        Check(Eval(new[]{Claim(100000,kind:"range")}).Slices[0].Cost.UpperAmount==150000,"range not averaged");
        Check(Eval(new[]{Claim(100000,kind:"from")}).Slices[0].Cost.UpperAmount==null,"from has no upper bound");
        Check(Eval(new[]{Claim(100000,kind:"estimate")}).Status=="estimate","estimate remains explicit");
        Check(Eval(new[]{Claim(0)}).Slices[0].Cost.LowerAmount==0,"sourced zero distinct from absence");
        Check(Eval(Array.Empty<KgPriceClaim>()).Slices[0].Cost.LowerAmount==null,"no price is not zero");
        Check(Eval(new[]{Claim(100.5m)}).Slices[0].Cost.LowerAmount==101,"VND rounding away from zero");
        var usd=Claim(100.55m); usd.Price.CurrencyCode="USD"; Check(Eval(new[]{usd}).Slices[0].Cost.LowerAmount==100.55m,"USD retained without conversion");
        var fee=Claim(); fee.Price.Tax="excluded"; fee.Terms.FeesState="unknown";
        Check(Eval(new[]{fee}).Slices[0].Warnings.Contains("tax_excluded"),"base calculation declares unadded taxes");
        Check(Eval(new[]{Claim()},Request() with { Requirements=new[]{Request().Requirements[0] with { Requirement="optional_unselected" }} }).Status=="not_applicable","unselected optional service not charged");
        Check(Eval(new[]{Claim(9999999999999999m,"per_trip")},group with { Requirements=new[]{group.Requirements[0] with { Quantity=2 }} }).Status=="unknown","large multiplication is bounded");
        Console.WriteLine("PASS: KG-4.3.2 per-person/group/room-night/vehicle/trip prices, source conflicts, conditions, date/channel scope, rounding, ranges and estimates.");
    }

    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        Pure();
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default);
        await graph.InitializeContract(default); await graph.InitializeOperationalContract(default); await graph.InitializePricingContract(default);
        var root=new KgEntity { TypeCode="Place",ContractVersion="1.0.0",Visibility="public" };
        kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=920001 });
        await kg.SaveChangesAsync();
        legacy.Locations.Add(new Location { LocationId=920001,Name="Synthetic price test",Address="Fixture" });
        legacy.LocationCatalogEntries.Add(new() { Id=920001,LocationId=920001,Status="approved",IsActive=true,Revision="unchanged",SourceUrl="https://example.org/fixture" }); await legacy.SaveChangesAsync();
        var now=DateTimeOffset.UtcNow; var day=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Asia/Ho_Chi_Minh").DateTime).AddDays(1);
        var source=new KgSource { SourceKey="price-calc:"+Guid.NewGuid(),SourceType="manual",Publisher="Synthetic only" };
        var policy=new KgSourcePolicy { SourceId=source.Id,Version="fixture",Status="approved",AllowStoreMetadata=true,AllowDisplay=true,RightsBasis="Synthetic test" };
        var doc=new KgSourceDocument { SourceId=source.Id,DocumentKey=Guid.NewGuid().ToString("N"),CanonicalUrl="https://example.org/fixture" };
        var run=new KgImportRun { ContractVersion="1.2.0",Kind="pricing_fixture",ActorKey="test" };
        var json=JsonSerializer.Serialize(new { sourceCheckedAt=now.AddMinutes(-1) });
        var version=new KgDocumentVersion { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=json,ContentHash=KgOntology.Hash(json),ReferenceUrl=doc.CanonicalUrl };
        var proof=new KgEvidenceFragment { DocumentVersionId=version.Id,ContentHash=version.ContentHash,Locator="fixture" };
        kg.AddRange(source,policy,doc,run,version,proof); await kg.SaveChangesAsync();
        var node=new KgEntity { TypeCode="PriceOffer",ContractVersion="1.2.0",Visibility="public" };
        var p=new KgPriceOffer { EntityId=node.Id,Item="Test only",Amount=100000,ParticipantCategory="all",Tax="included",Mandatory=true,Inclusions="Test entry" };
        var terms=new KgPriceTerms { EntityId=node.Id,ScopeEntityId=root.Id,ItemKey="service:entry",ServiceScope="visiting",QuantityBasis="person",EligibilityState="unrestricted",ComponentsState="complete",FeesState="complete",UseFrom=day,UseUntil=day.AddDays(3) };
        var context=KgOntology.Context(KgOntology.Strings(KgOntology.Pricing.Relations["PRICED_BY"].GetProperty("contextKeys")).Select(k=>(k,"fixture")).ToArray());
        var fact=new KgAssertion { SubjectId=root.Id,ObjectId=node.Id,ContractVersion="1.2.0",PredicateCode="PRICED_BY",ContextJson=context,ContextHash=KgOntology.Hash(context),
            ReviewState="validated",EvidenceStatus="supported",KnowledgeClass="sourced",ValidFrom=now.AddDays(-1).UtcDateTime,ValidTo=now.AddDays(5).UtcDateTime };
        kg.AddRange(node,p,terms,fact,new KgAssertionEvidence { AssertionId=fact.Id,EvidenceId=proof.Id },new KgReviewDecision { AssertionId=fact.Id,ActorKey="test",Action="approve_operational_v1",PolicyVersion="kg4-eligibility-v1",Note="Synthetic fixture" }); await kg.SaveChangesAsync(); kg.ChangeTracker.Clear();
        var service=new KgPricingService(kg,legacy,access);
        var req=new KgPriceCalculationRequest(Request() with { UseDate=day,Requirements=new[]{Request().Requirements[0] with { ScopeEntityId=root.Id }} });
        var result=await service.Calculate(req,default);
        Check(result.Calculation.Items.Single().Status=="valid" && result.References.Any(r=>r.SourceUrl==doc.CanonicalUrl),"SQL-backed approved source calculation and references");
        Check(result.Calculation.BudgetStatus=="not_evaluated","no whole-trip budget claim");
        var budgetRequest=new KgBudgetRequest(req with { Trip=req.Trip with { RequirementsState="complete",Budget=250000 } },
            KgBudgetCalculator.Categories.Select(c=>new KgBudgetCoverage(c,c=="visits"?"included":"excluded")).ToArray(),
            new[]{new KgBudgetAssignment("visit1","visits")});
        var budget=await service.CalculateBudget(budgetRequest,default);
        Check(budget.Budget.Status=="within" && budget.Budget.Subtotals.Single().PricedBaseLower==200000 && budget.References.Length>0,"SQL-backed budget uses the same sourced item calculations");
        var stored=await legacy.LocationCatalogEntries.SingleAsync(); stored.Status="archived"; await legacy.SaveChangesAsync();
        Check((await service.Calculate(req,default)).Calculation.Items[0].Status=="invalid","archived legacy catalog overrides stale KG active state");
        Check((await service.CalculateBudget(budgetRequest,default)).Budget.Status=="unknown","archived source cannot establish within budget");
        stored.Status="approved"; await legacy.SaveChangesAsync();
        var archived=await kg.Assertions.SingleAsync(a=>a.Id==fact.Id); archived.RecordedTo=DateTime.UtcNow; await kg.SaveChangesAsync();
        Check((await service.Calculate(req,default)).Calculation.Items[0].Status=="unknown","closed price assertion not used");
        // A recent insertion must not make an undated or stale manual source look fresh.
        foreach(var sourceJson in new[]{"{}","[]","{\"sourceCheckedAt\":123}",JsonSerializer.Serialize(new { sourceCheckedAt=now.AddDays(-30) })})
        {
            var v=new KgDocumentVersion { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=sourceJson,ContentHash=KgOntology.Hash(sourceJson),ReferenceUrl=doc.CanonicalUrl,RecordedAt=DateTime.UtcNow };
            var e=new KgEvidenceFragment { DocumentVersionId=v.Id,ContentHash=v.ContentHash,Locator="fixture" };
            var a=new KgAssertion { SubjectId=root.Id,ObjectId=node.Id,ContractVersion="1.2.0",PredicateCode="PRICED_BY",ContextJson=context,ContextHash=KgOntology.Hash(context),
                ReviewState="validated",EvidenceStatus="supported",KnowledgeClass="sourced",ValidFrom=now.AddDays(-1).UtcDateTime,ValidTo=now.AddDays(5).UtcDateTime };
            kg.AddRange(v,e,a,new KgAssertionEvidence { AssertionId=a.Id,EvidenceId=e.Id },new KgReviewDecision { AssertionId=a.Id,ActorKey="test",Action="approve_operational_v1",PolicyVersion="kg4-eligibility-v1",Note="Synthetic" });
            await kg.SaveChangesAsync();
            var checkedPrice=await service.Calculate(req,default);
            Check(checkedPrice.Calculation.Items[0].Status=="unknown","recorded-at does not substitute source freshness");
            Check(checkedPrice.Calculation.Items[0].Slices.SelectMany(s=>s.Cost.Reasons).Contains(sourceJson.Contains("\"sourceCheckedAt\":\"")?"stale_or_future_check":"source_check_time_unknown"),"specific source failure is returned");
            a.RecordedTo=DateTime.UtcNow; await kg.SaveChangesAsync();
        }
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        try { await service.Calculate(req,default); throw new Exception("non-editor was allowed"); } catch(UnauthorizedAccessException) { }
        try { await service.CalculateBudget(budgetRequest,default); throw new Exception("non-editor budget was allowed"); } catch(UnauthorizedAccessException) { }
        Check((await legacy.LocationCatalogEntries.SingleAsync()).Revision=="unchanged","read-only calculation does not edit catalog");
        Console.WriteLine("PASS: KG-4.3.2 source-backed reader, references, archive/retraction, editor authorization and no budget claim.");
    }
    private static void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
}
