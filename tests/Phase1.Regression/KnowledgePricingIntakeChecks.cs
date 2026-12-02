using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePricingIntakeChecks
{
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default); await graph.InitializePricingContract(default);
        var root=new KgEntity { TypeCode="Place",ContractVersion="1.0.0",Visibility="public" };
        kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=940001 }); await kg.SaveChangesAsync();
        legacy.Locations.Add(new Location { LocationId=940001,Name="Fixture Dinh I",Address="Synthetic" });
        legacy.LocationCatalogEntries.Add(new() { Id=940001,LocationId=940001,Status="approved",IsActive=true,Revision="identity-1",SourceUrl="https://example.org/place" }); await legacy.SaveChangesAsync();
        var review=new KgPricingReview(kg,legacy,access); var intake=new KgPricingIntake(kg,legacy,review,access);
        var now=DateTimeOffset.UtcNow; var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Asia/Ho_Chi_Minh").DateTime);
        var draft=new KgPricingDraft(Guid.Empty,"ready","https://example.org/price",now.AddMinutes(-1),"Synthetic source",
            new("Entry",100000,ParticipantCategory:"all",Tax:"included",Inclusions:"Entry",Mandatory:true),
            new("service:entry-ticket.part_1",EligibilityState:"unrestricted",ComponentsState:"complete",FeesState:"complete",UseFrom:today,UseUntil:today.AddDays(5)),
            Array.Empty<KgPriceRuleInput>(),Array.Empty<KgPriceComponentInput>(),now.AddDays(-1),now.AddDays(5));
        var row=new KgPricingIntakeRow(940001,"Fixture Dinh I",draft);
        var before=await kg.Assertions.CountAsync();
        var invalidRequest=new KgPricingIntakeRequest(new[]{row,row with { Name="Fixture Dinh II",Draft=draft with { OfferKey="wrong" } }});
        var invalid=await intake.Import(invalidRequest,default);
        Check(invalid.Items[1].Error!=null && await kg.Assertions.CountAsync()==before,"ordinal identity mismatch rejected before writes");
        await Reject<ArgumentException>(()=>intake.Import(invalidRequest with { Commit=true,PreviewHash=invalid.PreviewHash },default),"invalid batch cannot commit");
        var request=new KgPricingIntakeRequest(new[]{row,row with { Draft=draft with { OfferKey="missing",ValidTo=null } }});
        var preview=await intake.Import(request,default);
        Check(preview.ReadyFields==1 && preview.NeedsData==1 && await kg.Assertions.CountAsync()==before,"preview is read-only, completeness is not approval");
        var entry=await legacy.LocationCatalogEntries.SingleAsync(); entry.Revision="identity-2"; await legacy.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>intake.Import(request with { Commit=true,PreviewHash=preview.PreviewHash },default),"stale identity preview rejected");
        entry.Revision="identity-1"; await legacy.SaveChangesAsync();
        var committed=await intake.Import(request with { Commit=true,PreviewHash=preview.PreviewHash },default);
        Check(committed.Items.All(r=>r.State=="pending" && r.VersionId.HasValue),"all intake rows remain pending, no implicit publication");
        var count=await kg.Assertions.CountAsync(); var repeated=await intake.Import(request with { Commit=true,PreviewHash=preview.PreviewHash },default);
        Check(repeated.Items.Select(r=>r.VersionId).SequenceEqual(committed.Items.Select(r=>r.VersionId)) && await kg.Assertions.CountAsync()==count,"reimport does not duplicate proposals");
        var ready=await review.Preview(committed.Items[0].VersionId!.Value,default); var missing=await review.Preview(committed.Items[1].VersionId!.Value,default);
        var batch=await intake.ReviewBatch(new(new[]{new KgPricingDecision(ready.VersionId,ready.Revision,"approve","Fixture bulk review"),new KgPricingDecision(missing.VersionId,missing.Revision,"approve","Fixture bulk review")}),default);
        Check(batch[0].Applied && !batch[1].Applied && (await review.Preview(missing.VersionId,default)).State=="pending","batch applies per-record and skips incomplete rows");
        missing=await review.Preview(missing.VersionId,default);
        Check((await intake.ReviewBatch(new(new[]{new KgPricingDecision(missing.VersionId,missing.Revision,"reject","Insufficient source")}),default)).Single().Applied,"batch rejection records reasons");
        var flagged=await review.Submit(draft with { EntityId=root.Id,OfferKey="flagged",SourceReviewFlags=new[]{"unsupported_conditions"} },default);
        await Reject<InvalidOperationException>(()=>review.Review(new(flagged.VersionId,flagged.Revision,"approve","Must not bypass source flags"),default),"source warning blocks individual approval too");
        Check(flagged.DataGaps!.Contains("unsupported_conditions"),"source warning is visible to intake/editor");
        using var stream=typeof(KgPricingPilot).Assembly.GetManifestResourceStream("TravelPlannerAPI.KnowledgeGraph.pricing-pilot.json")!;
        var pilot=(await JsonSerializer.DeserializeAsync<KgPricingIntakeRequest>(stream,new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        Check(pilot.Items.Length==8 && pilot.Items.Select(i=>i.CatalogId).Distinct().Count()==3,"pilot covers three canonical suppliers and eight offers");
        foreach(var p in pilot.Items) { KgPricingReview.Validate(p.Draft with { EntityId=root.Id }); Check(p.Draft.ValidFrom==null && p.Draft.ValidTo==null && KgPricingReadiness.Gaps(p.Draft).Length>0,"pilot never fabricates effective periods"); }
        Check(pilot.Items.Count(i=>i.Draft.SourceReviewFlags?.Contains("unsupported_conditions")==true)==4,"unsupported ride safety conditions are held");
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        await Reject<UnauthorizedAccessException>(()=>intake.Import(request,default),"non-editor cannot intake");
        await Reject<UnauthorizedAccessException>(()=>intake.ReviewBatch(new(Array.Empty<KgPricingDecision>()),default),"non-editor cannot bulk review");
        Console.WriteLine("PASS: KG-4.3.5 identity-safe batch preview/import, stale hashes, idempotency, readiness gates, per-record decisions, source holds and pilot coverage.");
    }
    private static void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
    private static async Task Reject<T>(Func<Task> action,string message) where T:Exception {try {await action();} catch(T) {return;} throw new Exception(message);}
}

