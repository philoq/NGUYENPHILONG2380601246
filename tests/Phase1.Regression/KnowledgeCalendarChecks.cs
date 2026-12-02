using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeCalendarChecks
{
    private static readonly DateTimeOffset Day=new(2026,10,27,0,0,0,TimeSpan.FromHours(7));
    private static KgOperationalCheck Good(Guid id)=>new("valid",Array.Empty<string>(),new[]{id},new[]{Guid.NewGuid()});
    private static KgCalendarClaim Calendar(string pattern="weekly",string tier="weekly",int start=540,int end=1020,int? last=null)
    {
        var a=new KgAssertion { Id=Guid.NewGuid(),ValidFrom=Day.AddDays(-10).UtcDateTime,ValidTo=Day.AddDays(10).UtcDateTime };
        var windows=pattern=="weekly"?Enumerable.Range(0,7).Select(d=>new KgOpeningWindow { Weekday=d,StartMinute=start,EndMinute=end,LastAdmissionMinute=last }).ToArray():Array.Empty<KgOpeningWindow>();
        return new(a,new() { EntityId=Guid.NewGuid(),Pattern=pattern,Timezone="Asia/Ho_Chi_Minh",ServiceScope="visiting",WindowCount=windows.Length },windows,tier,Good(a.Id),Array.Empty<KgCalendarExceptionClaim>(),true);
    }
    private static KgCalendarExceptionClaim Exception(DateOnly date,string kind,int priority=100,int start=600,int end=720)
    {
        var a=new KgAssertion { Id=Guid.NewGuid(),ValidFrom=Day.AddDays(-10).UtcDateTime,ValidTo=Day.AddDays(10).UtcDateTime };
        var windows=kind=="custom"?new[]{new KgOpeningWindow { StartMinute=start,EndMinute=end }}:Array.Empty<KgOpeningWindow>();
        return new(a,new() { LocalDate=date,ExceptionKind=kind,Priority=priority,WindowCount=windows.Length },windows,Good(a.Id),true);
    }
    private static KgVisitResult Eval(KgCalendarClaim[] calendars,int hour=10,int minute=0,int duration=60,int buffer=0,
        KgAdmissionClaim[]? admission=null,KgOperationClaim[]? operation=null,DateTimeOffset? arrival=null) => KgVisitCalendar.Evaluate(
        new(arrival??Day.AddHours(hour).AddMinutes(minute),duration,buffer),calendars,
        admission??new[]{new KgAdmissionClaim(new() { VisitorAccess="allowed" },Good(Guid.NewGuid()))},
        operation??new[]{new KgOperationClaim(new() { Status="operating" },Good(Guid.NewGuid()))});

    public static void Pure()
    {
        Check(Eval(new[]{Calendar()}).Status=="valid","whole visit within sourced window");
        Check(Eval(new[]{Calendar()},16,duration:60).Status=="valid","finish exactly at closing allowed");
        Check(Eval(new[]{Calendar()},16,duration:60,buffer:1).HoursStatus=="invalid","exit buffer must fit before closing");
        Check(Eval(new[]{Calendar(last:960)},16,minute:1,duration:10).Reasons.Contains("after_last_admission"),"last admission independently enforced");
        Check(Eval(new[]{Calendar(last:960)},16,duration:30).Status=="valid","exact last admission boundary allowed");
        Check(Eval(new[]{Calendar() with { NoSeparateLastAdmission=false }}).HoursStatus=="unknown","missing cutoff is not a claim of no cutoff");
        var lunch=Calendar(); lunch=lunch with { Windows=Enumerable.Range(0,7).SelectMany(d=>new[]{
            new KgOpeningWindow { Weekday=d,StartMinute=540,EndMinute=720 },new KgOpeningWindow { Weekday=d,StartMinute=780,EndMinute=1020 }}).ToArray() };
        Check(Eval(new[]{lunch},11,minute:30,duration:120).HoursStatus=="invalid","lunch gap cannot be crossed");
        Check(Eval(new[]{Calendar(start:1320,end:1560)},hour:0,minute:30).Status=="valid","previous-day overnight window applies after midnight");
        var overnight=Calendar(start:1320,end:1560) with { Exceptions=new[]{Exception(DateOnly.FromDateTime(Day.DateTime),"closed")} };
        Check(Eval(new[]{overnight},hour:0,minute:30).HoursStatus=="invalid","closed date cuts previous day's overnight spillover");
        var holiday=Calendar() with { Exceptions=new[]{Exception(DateOnly.FromDateTime(Day.DateTime),"closed")} };
        Check(Eval(new[]{holiday}).HoursStatus=="invalid","holiday overrides normal weekly hours");
        var special=Calendar() with { Exceptions=new[]{Exception(DateOnly.FromDateTime(Day.DateTime),"custom",start:600,end:720)} };
        Check(Eval(new[]{special}).HoursStatus=="valid" && Eval(new[]{special},14).HoursStatus=="invalid","date-specific custom hours replace weekly hours");
        var conflict=Calendar() with { Exceptions=new[]{Exception(DateOnly.FromDateTime(Day.DateTime),"closed"),Exception(DateOnly.FromDateTime(Day.DateTime),"custom")} };
        Check(Eval(new[]{conflict}).HoursStatus=="unknown","equal-priority conflicting exceptions do not silently pick latest");
        var priority=Calendar() with { Exceptions=new[]{Exception(DateOnly.FromDateTime(Day.DateTime),"closed",10),Exception(DateOnly.FromDateTime(Day.DateTime),"custom",100)} };
        Check(Eval(new[]{priority}).HoursStatus=="valid","explicit higher priority exception wins");
        Check(Eval(new[]{Calendar(),Calendar("closed","date_range")}).HoursStatus=="invalid","dated calendar takes priority over weekly");
        var expired=Calendar("closed","date_range"); expired.Assertion.ValidTo=Day.AddDays(-2).UtcDateTime;
        Check(Eval(new[]{Calendar(),expired}).Status=="valid","expired dated calendar does not mask current weekly hours");
        Check(Eval(new[]{Calendar(),Calendar(start:600,end:720)}).HoursStatus=="unknown","conflicting weekly sources produce unknown");
        Check(Eval(new[]{Calendar()},admission:Array.Empty<KgAdmissionClaim>()).Status=="unknown","Dinh II name or hours do not imply visitor permission");
        Check(Eval(new[]{Calendar()},admission:new[]{new KgAdmissionClaim(new(){VisitorAccess="restricted",Conditions="Requires approval"},Good(Guid.NewGuid()))}).Status=="unknown","restricted visitor conditions are not assumed satisfied");
        Check(Eval(new[]{Calendar()},operation:new[]{new KgOperationClaim(new(){Status="temporarily_closed"},Good(Guid.NewGuid()))}).Status=="invalid","temporary closure blocks otherwise valid calendar");
        Check(Eval(new[]{Calendar()},operation:Array.Empty<KgOperationClaim>()).Status=="unknown","absence of operation observation is explicit");
        Check(Eval(new[]{Calendar("unknown")}).HoursStatus=="unknown","unknown is not 24/7");
        Check(Eval(new[]{Calendar("always_open")},hour:23,duration:120).Status=="valid","24/7 with evidence spans dates");
        var partial=Calendar(); partial.Assertion.ValidTo=Day.AddHours(10.5).UtcDateTime;
        Check(Eval(new[]{partial}).HoursStatus=="unknown","source validity must cover the whole visit");
        var dst=Calendar(start:120,end:240); dst.Payload.Timezone="America/New_York";
        dst.Assertion.ValidFrom=new DateTime(2026,3,1,0,0,0,DateTimeKind.Utc); dst.Assertion.ValidTo=new DateTime(2026,4,1,0,0,0,DateTimeKind.Utc);
        Check(Eval(new[]{dst},arrival:new DateTimeOffset(2026,3,8,3,0,0,TimeSpan.FromHours(-4))).HoursStatus=="unknown","DST nonexistent clock is not silently shifted");
        Throws(()=>KgVisitCalendar.Validate(new(Day,0)),"zero duration rejected");
        Console.WriteLine("PASS: KG-4.2 calendar boundaries, overnight, holidays, priorities, last entry, source validity, DST and admission.");
    }

    public static async Task RunAsync(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        Pure();
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Catalog:EditorUserIds:0"]="1" }).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default);
        var root=new KgEntity { TypeCode="Place",ContractVersion="1.0.0",CreatedAt=DateTime.UtcNow };
        kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" },new KgLegacyBinding { EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=910001,OriginRevision="fixture" });
        await kg.SaveChangesAsync();
        legacy.Locations.Add(new Location { LocationId=910001,Name="Synthetic operating fixture",Address="Fixture" });
        legacy.LocationCatalogEntries.Add(new() { Id=910001,LocationId=910001,Kind="attraction",Status="approved",IsActive=true,Revision="original",SourceUrl="https://example.org/place" });
        await legacy.SaveChangesAsync();
        var review=new KgOperatingReview(kg,legacy,access); var visits=new KgVisitValidation(kg,legacy,access);
        var now=DateTimeOffset.UtcNow; var arrival=new DateTimeOffset(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Asia/Ho_Chi_Minh").Date.AddDays(1).AddHours(10),TimeSpan.FromHours(7));
        var draft=new KgOperatingDraft(root.Id,"https://example.org/hours","Synthetic source",now.AddMinutes(-1),"Synthetic fixture only",
            ValidFrom:now.AddDays(-1),ValidTo:now.AddDays(5),Hours:new("weekly","Asia/Ho_Chi_Minh",Enumerable.Range(0,7).Select(d=>new KgWindowDraft(d,540,1020)).ToArray(),NoSeparateLastAdmission:true),
            Admission:new("allowed"),OperationalStatus:"operating",StatusObservedAt:now.AddMinutes(-2));
        var proposal=await review.Submit(draft,default);
        Check((await review.Submit(draft,default)).VersionId==proposal.VersionId,"proposal submission idempotent");
        Check(Status(await visits.Inspect(root.Id,new(arrival,60),default))=="unknown","pending facts cannot verify visits");
        var request=new KgOperatingDecision(proposal.VersionId,proposal.Revision,"approve","Fixture review",proposal.Fields.Select(f=>f.AssertionId).ToArray());
        var approved=await review.Review(request,default);
        Check(Status(await visits.Inspect(root.Id,new(arrival,60),default))=="valid","approved sourced fields validate full visit");
        Check((await legacy.LocationCatalogEntries.SingleAsync()).Revision=="original","operating review does not re-review catalog identity");
        var catalogEntry=await legacy.LocationCatalogEntries.SingleAsync(); catalogEntry.Status="archived"; await legacy.SaveChangesAsync();
        Check(Status(await visits.Inspect(root.Id,new(arrival,60),default))=="invalid","catalog archive blocks use even if KG sync lags");
        catalogEntry.Status="approved"; await legacy.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>review.Review(request,default),"stale review cannot overwrite newer decision");
        var sourceContent=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==proposal.VersionId);
        Check(sourceContent.FetchedAt==null && sourceContent.CaptureKind=="legacy_record","manual review never fabricates external fetch timestamp");
        Check(!await kg.Policies.AnyAsync(p=>p.SourceId==kg.Sources.Single(s=>s.SourceKey=="internal:operating-review").Id && p.AllowModelInference),"review does not grant LLM reuse rights");
        var holidayDate=DateOnly.FromDateTime(arrival.DateTime);
        var changed=await review.Submit(draft with { Note="Add sourced holiday",Exceptions=new[]{new KgExceptionDraft(holidayDate,"closed",100,Array.Empty<KgWindowDraft>())} },default);
        Check(Status(await visits.Inspect(root.Id,new(arrival,60),default))=="valid","pending proposal cannot invalidate published calendar");
        var exceptionId=changed.Fields.Single(f=>f.Field=="HAS_SCHEDULE_EXCEPTION").AssertionId;
        await Reject<ArgumentException>(()=>review.Review(new(changed.VersionId,changed.Revision,"approve","Cannot publish orphan exception",new[]{exceptionId}),default),"exception requires approved parent");
        changed=await review.Preview(changed.VersionId,default);
        await review.Review(new(changed.VersionId,changed.Revision,"approve","Approve holiday with parent",changed.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray()),default);
        Check(Status(await visits.Inspect(root.Id,new(arrival,60),default))=="invalid","published holiday closes venue for test date");
        var incomplete=await review.Submit(draft with { SourceUrl="https://example.org/other",ValidFrom=null,ValidTo=null,Note="Undated reference" },default);
        await review.Review(new(incomplete.VersionId,incomplete.Revision,"approve","Preserve unknown effective dates",incomplete.Fields.Where(f=>f.State=="pending").Select(f=>f.AssertionId).ToArray()),default);
        Check(Status(await visits.Inspect(root.Id,new(arrival.AddDays(1),60),default))=="unknown","undated source is not promoted to verified future calendar");
        var reject=await review.Submit(draft with { SourceUrl="https://example.org/rejected",Note="Rejected fixture" },default);
        var rejected=await review.Review(new(reject.VersionId,reject.Revision,"reject","Insufficient source",reject.Fields.Select(f=>f.AssertionId).ToArray()),default);
        Check(rejected.Fields.All(f=>f.State=="rejected"),"rejection keeps auditable proposal history");
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        await Reject<UnauthorizedAccessException>(()=>review.Submit(draft,default),"non-editor cannot submit operating facts");
        await Reject<UnauthorizedAccessException>(()=>visits.Inspect(root.Id,new(arrival,60),default),"control calendar inspector requires editor");
        Console.WriteLine("PASS: KG-4.2 proposal/review lifecycle, provenance, field approvals, concurrency, source scope and visit inspection.");
    }
    private static string? Status(object o)=>JsonSerializer.SerializeToElement(o).GetProperty("Result").GetProperty("Status").GetString();
    private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    private static void Throws(Action action,string message) { try {action();} catch(ArgumentException) {return;} throw new Exception(message); }
    private static async Task Reject<T>(Func<Task> action,string message) where T:Exception {try {await action();} catch(T) {return;} throw new Exception(message);}
}
