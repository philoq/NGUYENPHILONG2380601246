using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePricingReviewChecks
{
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default); await graph.InitializePricingContract(default);
        var root=new KgEntity { TypeCode="Place",ContractVersion="1.0.0",CreatedAt=DateTime.UtcNow };
        kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=930001 }); await kg.SaveChangesAsync();
        legacy.Locations.Add(new Location { LocationId=930001,Name="Synthetic pricing review",Address="Fixture" });
        legacy.LocationCatalogEntries.Add(new() { Id=930001,LocationId=930001,Kind="attraction",Status="approved",IsActive=true,Revision="identity-original",SourceUrl="https://example.org/fixture" }); await legacy.SaveChangesAsync();
        var review=new KgPricingReview(kg,legacy,access); var calculator=new KgPricingService(kg,legacy,access);
        var now=DateTimeOffset.UtcNow; var day=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Asia/Ho_Chi_Minh").DateTime).AddDays(1);
        var draft=new KgPricingDraft(root.Id,"entry-adult","https://example.org/pricing",now.AddMinutes(-1),"Synthetic source only",
            new("Entry",100000,ParticipantCategory:"adult",Tax:"included",Inclusions:"Entry only",Mandatory:true),
            new("service:entry",EligibilityState:"rules",ComponentsState:"complete",FeesState:"complete",UseFrom:day,UseUntil:day.AddDays(5)),
            new[]{new KgPriceRuleInput(MinAge:12)},Array.Empty<KgPriceComponentInput>(),now.AddDays(-1),now.AddDays(7));
        var req=new KgPriceCalculationRequest(new(day,"Asia/Ho_Chi_Minh",new[]{new KgPricingGuest("adult",30)},new[]{new KgCostRequirement("visit1",root.Id,"service:entry","mandatory")}));
        async Task<decimal?> Amount()=> (await calculator.Calculate(req,default)).Calculation.Items[0].Slices[0].Cost.LowerAmount;
        await Reject<ArgumentException>(()=>review.Submit(draft with { Price=draft.Price with { Amount=null } },default),"blank price must not become zero");
        var first=await review.Submit(draft,default);
        Check((await review.Submit(draft,default)).VersionId==first.VersionId,"submission idempotent");
        Check(first.State=="pending" && await Amount()==null,"pending price cannot be used");
        var approved=await review.Review(new(first.VersionId,first.Revision,"approve","Fixture verified"),default);
        Check(approved.State=="approved" && await Amount()==100000,"approved price and rule published together");
        Check(approved.Decisions?.Single().Note=="Fixture verified","review reason and actor are retrievable after approval");
        await Reject<DbUpdateConcurrencyException>(()=>review.Review(new(first.VersionId,first.Revision,"approve","Stale"),default),"stale decision rejected");
        var saved=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==first.VersionId);
        Check(saved.FetchedAt==null && saved.CaptureKind=="legacy_record","manual source never fabricates fetch");
        var policy=await kg.Policies.AsNoTracking().SingleAsync(p=>p.Id==saved.PolicyId);
        Check(!policy.AllowModelInference && !policy.AllowFetch && policy.AllowDisplay,"display does not grant model or fetch rights");
        var changed=await review.Submit(draft with { Price=draft.Price with { Amount=120000 },Note="Updated source" },default);
        Check(changed.PreviousDraft?.Price.Amount==100000 && await Amount()==100000,"previous draft available; pending update preserves published price");
        await review.Review(new(changed.VersionId,changed.Revision,"approve","Update verified"),default);
        Check(await Amount()==120000 && (await review.Preview(first.VersionId,default)).State=="superseded","update closes old price without overwriting history");
        var current=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==root.Id && a.PredicateCode=="PRICED_BY" && a.RecordedTo==null && a.ReviewState=="validated").SingleAsync();
        Check(await kg.Assertions.CountAsync(a=>a.SubjectId==current.ObjectId && a.PredicateCode=="HAS_ELIGIBILITY" && a.RecordedTo==null && a.ReviewState=="validated")==1,"exactly one complete approved rule set");
        var rejected=await review.Submit(draft with { OfferKey="rejected",Note="Reject fixture" },default);
        var rejectResult=await review.Review(new(rejected.VersionId,rejected.Revision,"reject","Insufficient data"),default);
        Check(rejectResult.State=="rejected" && await Amount()==120000,"rejection audited and published price preserved");
        Check(rejectResult.Decisions?.Single().Action=="reject_pricing_v1","rejection reason is retained in queue history");
        var old=await review.Submit(draft with { OfferKey="revision-test",Note="Old draft" },default);
        await review.Submit(draft with { OfferKey="revision-test",Note="New draft" },default);
        old=await review.Preview(old.VersionId,default);
        await Reject<InvalidOperationException>(()=>review.Review(new(old.VersionId,old.Revision,"approve","Old source"),default),"newer proposal blocks older approval");
        var archived=await legacy.LocationCatalogEntries.SingleAsync(); archived.Status="archived"; await legacy.SaveChangesAsync();
        await Reject<ArgumentException>(()=>review.Submit(draft with { OfferKey="unused" },default),"archived identity cannot receive price proposals");
        archived.Status="approved"; await legacy.SaveChangesAsync();
        for(var i=0;i<16;i++) await review.Submit(draft with { OfferKey="page-"+i },default);
        var page1=await review.Queue(root.Id,1,default); var page2=await review.Queue(root.Id,2,default);
        Check(page1.Items.Length==20 && page1.HasMore && page2.Items.Length>0 && !page1.Items.Select(r=>r.VersionId).Intersect(page2.Items.Select(r=>r.VersionId)).Any(),"pagination scoped to entity and stable order");
        var estimateDraft=draft with { OfferKey="estimate",Terms=draft.Terms with { ItemKey="service:estimate" },Price=draft.Price with { PriceKind="estimate",Basis="planning_estimate",Amount=50000 } };
        var estimate=await review.Submit(estimateDraft,default);
        await review.Review(new(estimate.VersionId,estimate.Revision,"approve","Estimate explicitly labelled"),default);
        var estimateReq=req with { Trip=req.Trip with { Requirements=new[]{req.Trip.Requirements[0] with { ItemKey="service:estimate" }} } };
        Check((await calculator.Calculate(estimateReq,default)).Calculation.Items[0].Status=="estimate","approved estimate never becomes verified price");
        var independent=await review.Submit(draft with { SourceUrl="https://example.org/other",Price=draft.Price with { Amount=90000 } },default);
        await review.Review(new(independent.VersionId,independent.Revision,"approve","Independent source"),default);
        Check(await Amount()==null,"independent source remains a conflict, not silent overwrite");
        Check((await legacy.LocationCatalogEntries.SingleAsync()).Revision=="identity-original","pricing review does not re-review catalog identity");
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        await Reject<UnauthorizedAccessException>(()=>review.Queue(root.Id,1,default),"non-editor cannot view control queue");
        await Reject<UnauthorizedAccessException>(()=>review.Submit(draft,default),"non-editor cannot submit");
        await Reject<UnauthorizedAccessException>(()=>review.Review(new(first.VersionId,first.Revision,"reject","No permission"),default),"non-editor cannot review");
        Console.WriteLine("PASS: KG-4.3.4 atomic price review, pagination, source history, stale decisions, rejection, complete rules, estimates and permissions.");
    }
    private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    private static async Task Reject<T>(Func<Task> action,string message) where T:Exception { try { await action(); } catch(T) { return; } throw new Exception(message); }
}
