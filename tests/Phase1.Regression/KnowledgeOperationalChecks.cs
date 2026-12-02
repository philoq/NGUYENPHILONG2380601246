using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeOperationalChecks
{
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options = null)
    {
        options ??= new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var kg = new KnowledgeGraphDbContext(options);
        if (kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, "1") }, "Test")) } };
        var access = new CatalogAccess(http, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["Catalog:EditorUserIds:0"]="1" }).Build());
        var service = new KnowledgeGraphService(kg, legacy, access, KgOntology.Default);
        await service.InitializeContract(default);
        await service.InitializeOperationalContract(default);
        var registered = await kg.Contracts.CountAsync(); await service.InitializeOperationalContract(default);
        Check(registered == await kg.Contracts.CountAsync() && await kg.Contracts.AnyAsync(c => c.Version=="1.0.0") &&
            await kg.Contracts.AnyAsync(c => c.Version=="1.1.0"), "register both contracts idempotently without replacing v1");
        Check(KgOntology.Default.ImplementedTypes.Count == 6 && KgOntology.Operations.ImplementedTypes.Count == 14,
            "v1 core stays frozen; v1.1 opens eight typed operational nodes");
        var root = new KgEntity { TypeCode="Place", ContractVersion="1.0.0", Visibility="public", CreatedAt=DateTime.UtcNow };
        kg.Entities.Add(root); kg.Places.Add(new() { EntityId=root.Id, PlaceKind="attraction" }); await kg.SaveChangesAsync();
        var now = DateTime.UtcNow;
        var source = new KgSource { SourceKey="kg41-test:"+Guid.NewGuid(), Publisher="Synthetic fixture", SourceType="manual" };
        var policy = new KgSourcePolicy { SourceId=source.Id, Version="test-v1", Status="approved", AllowStoreMetadata=true,
            AllowDisplay=true, AllowModelInference=false, RightsBasis="Synthetic test data", RecordedAt=now };
        var doc = new KgSourceDocument { SourceId=source.Id, DocumentKey=Guid.NewGuid().ToString("N"), CanonicalUrl="https://example.org/kg41" };
        var run = new KgImportRun { ContractVersion="1.1.0", ActorKey="test", Status="completed" };
        var version = new KgDocumentVersion { DocumentId=doc.Id, PolicyId=policy.Id, ImportRunId=run.Id,
            ContentJson="{}", ContentHash=KgOntology.Hash("{}"), RecordedAt=now };
        var evidence = new KgEvidenceFragment { DocumentVersionId=version.Id, Locator="fixture", ContentHash=version.ContentHash };
        kg.AddRange(source,policy,doc,run,version,evidence); await kg.SaveChangesAsync();
        var schedule = new KgEntity { TypeCode="OpeningSchedule", ContractVersion="1.1.0", Visibility="public", CreatedAt=now };
        var payload = new KgOpeningSchedule { EntityId=schedule.Id, Pattern="weekly" };
        var window = new KgOpeningWindow { OwnerEntityId=schedule.Id, Weekday=1, StartMinute=22*60, EndMinute=26*60, LastAdmissionMinute=25*60 };
        var context = KgOntology.Context(("serviceScope","visiting"));
        var assertion = new KgAssertion { SubjectId=root.Id, ObjectId=schedule.Id, PredicateCode="HAS_OPENING_SCHEDULE", ContractVersion="1.1.0",
            ContextJson=context, ContextHash=KgOntology.Hash(context), ReviewState="validated", EvidenceStatus="supported",
            ValidFrom=now.AddDays(-1), ValidTo=now.AddDays(5), RecordedAt=now, OriginKey="kg41-test", OriginRevision="1" };
        kg.AddRange(schedule,payload,window,assertion,new KgAssertionEvidence { AssertionId=assertion.Id, EvidenceId=evidence.Id },
            new KgReviewDecision { AssertionId=assertion.Id, ActorKey="test:1", Action="approve_operational_v1", PolicyVersion="kg4-eligibility-v1", DecidedAt=now });
        await kg.SaveChangesAsync(); kg.ChangeTracker.Clear();
        Check(await kg.Entities.AnyAsync(e => e.Id==root.Id && e.ContractVersion=="1.0.0") && await kg.Assertions.AnyAsync(a => a.Id==assertion.Id),
            "1.1 assertion references original 1.0 identity without migration of ID");
        Check(await kg.OpeningWindows.AnyAsync(w => w.Id==window.Id && w.EndMinute==1560), "overnight window persisted without truncating to same day");
        var inspector = new KgOperationalEligibility(kg,access);
        var display = JsonSerializer.SerializeToElement(await inspector.Inspect(root.Id,DateTimeOffset.UtcNow,"display",default));
        Check(display.GetProperty("Fields").GetProperty("hours").GetProperty("Status").GetString()=="valid" &&
            display.GetProperty("VisitValidation").GetString()=="not_evaluated", "eligible source does not claim visit verification");
        var inference = JsonSerializer.Serialize(await inspector.Inspect(root.Id,DateTimeOffset.UtcNow,"model_inference",default));
        Check(inference.Contains("source_use_not_allowed"), "display rights do not grant model inference");
        Check(display.GetProperty("Fields").GetProperty("price").GetProperty("Status").GetString()=="unknown", "missing prices remain unknown");
        var persisted = await kg.OpeningSchedules.SingleAsync(s => s.EntityId==schedule.Id); persisted.Pattern="always_open";
        await Reject<InvalidOperationException>(() => kg.SaveChangesAsync(), "immutable schedule payload"); kg.ChangeTracker.Clear();
        kg.OpeningWindows.Add(new() { OwnerEntityId=schedule.Id, Weekday=2, StartMinute=540, EndMinute=600 });
        await Reject<InvalidOperationException>(() => kg.SaveChangesAsync(), "cannot append windows to a stored version"); kg.ChangeTracker.Clear();
        var bad = new KgEntity { TypeCode="OpeningSchedule", ContractVersion="1.1.0" };
        kg.AddRange(bad,new KgOpeningSchedule { EntityId=bad.Id, Pattern="weekly" },
            new KgOpeningWindow { OwnerEntityId=bad.Id, Weekday=6, StartMinute=1380, EndMinute=1500 },
            new KgOpeningWindow { OwnerEntityId=bad.Id, Weekday=0, StartMinute=30, EndMinute=90 });
        await Reject<ArgumentException>(() => kg.SaveChangesAsync(), "week boundary overnight overlap rejected"); kg.ChangeTracker.Clear();
        var route = new KgEntity { TypeCode="RouteEstimate", ContractVersion="1.1.0" };
        kg.AddRange(route,new KgRouteEstimate { EntityId=route.Id, Provider="fixture", ProfileVersion="car-v1", CheckedAt=now,
            FromPositionId=Guid.NewGuid(), ToPositionId=Guid.NewGuid() });
        await Reject<ArgumentException>(() => kg.SaveChangesAsync(), "route requires typed directional endpoints and mode"); kg.ChangeTracker.Clear();
        var routeEntity = new KgEntity { TypeCode="RouteEstimate", ContractVersion="1.1.0", CreatedAt=now };
        var modeEntity = new KgEntity { TypeCode="TravelMode", ContractVersion="1.1.0", CreatedAt=now };
        var from = new KgEntity { TypeCode="AccessPoint", ContractVersion="1.0.0", CreatedAt=now };
        var to = new KgEntity { TypeCode="AccessPoint", ContractVersion="1.0.0", CreatedAt=now };
        var p1 = new KgEntity { TypeCode="GeoPosition", ContractVersion="1.0.0", CreatedAt=now };
        var p2 = new KgEntity { TypeCode="GeoPosition", ContractVersion="1.0.0", CreatedAt=now };
        kg.AddRange(routeEntity,modeEntity,from,to,p1,p2,
            new KgAccessPoint { EntityId=from.Id },new KgAccessPoint { EntityId=to.Id },
            new KgPosition { EntityId=p1.Id, Latitude=11.94, Longitude=108.44 },
            new KgPosition { EntityId=p2.Id, Latitude=11.95, Longitude=108.45 },
            new KgTravelMode { EntityId=modeEntity.Id, Mode="car", ProfileVersion="car-v1" },
            new KgRouteEstimate { EntityId=routeEntity.Id, Provider="fixture", ProfileVersion="car-v1", CheckedAt=now,
                FromPositionId=p1.Id, ToPositionId=p2.Id, Status="no_route" });
        foreach (var (predicate, target) in new[] { ("ROUTE_FROM",from.Id),("ROUTE_TO",to.Id),("USING_MODE",modeEntity.Id) })
        {
            var link = new KgAssertion { SubjectId=routeEntity.Id, ObjectId=target, PredicateCode=predicate, ContractVersion="1.1.0",
                ContextJson="{}", ContextHash=KgOntology.Hash("{}"), RecordedAt=now, OriginKey="route-fixture", OriginRevision="1" };
            kg.AddRange(link,new KgAssertionEvidence { AssertionId=link.Id, EvidenceId=evidence.Id });
        }
        foreach (var (accessId, positionId) in new[] { (from.Id,p1.Id), (to.Id,p2.Id) })
        {
            var positionContext = KgOntology.Context(("positionRole","point"));
            var link = new KgAssertion { SubjectId=accessId, ObjectId=positionId, PredicateCode="HAS_POSITION", ContractVersion="1.0.0",
                ContextJson=positionContext, ContextHash=KgOntology.Hash(positionContext), RecordedAt=now, OriginKey="route-position-fixture", OriginRevision="1" };
            kg.AddRange(link,new KgAssertionEvidence { AssertionId=link.Id, EvidenceId=evidence.Id });
        }
        await kg.SaveChangesAsync(); kg.ChangeTracker.Clear();
        Check(await kg.RouteEstimates.AnyAsync(r => r.EntityId==routeEntity.Id && r.RawSeconds==null && r.DataVersion==null),
            "no-route preserves unknown duration and map version rather than zero");
        var priceEntity = new KgEntity { TypeCode="PriceOffer", ContractVersion="1.1.0", CreatedAt=now };
        kg.AddRange(priceEntity,new KgPriceOffer { EntityId=priceEntity.Id, Item="Synthetic room", Amount=500000,
            ChargeUnit="per_room_per_night", Inclusions="One room-night only" });
        await kg.SaveChangesAsync(); kg.ChangeTracker.Clear();
        Check(await kg.PriceOffers.AnyAsync(p => p.EntityId==priceEntity.Id && p.Amount==500000m && p.Mandatory==null),
            "typed room-night price persists without assuming mandatory fees");
        if (kg.Database.IsSqlServer())
        {
            await Reject<SqlException>(() => kg.Database.ExecuteSqlRawAsync("UPDATE dbo.KgOpeningSchedules SET Pattern='closed'"), "SQL rejects schedule mutation");
            await Reject<SqlException>(() => kg.Database.ExecuteSqlRawAsync("DELETE FROM dbo.KgOpeningWindows"), "SQL rejects window deletion");
            await Reject<SqlException>(() => kg.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.KgOpeningWindows(Id,OwnerEntityId,Weekday,StartMinute,EndMinute,LastAdmissionMinute) VALUES({Guid.NewGuid()},{schedule.Id},2,540,600,NULL)"), "SQL rejects append to referenced schedule");
            await Reject<SqlException>(() => kg.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.KgPriceOffers(EntityId,Item,CurrencyCode,ChargeUnit,PriceKind,Amount,UpperAmount,ParticipantCategory,Basis,Tax,Inclusions,BookingChannel,Mandatory) VALUES({root.Id},N'test','VND','per_person','exact',0,NULL,'all','listed','unknown',N'fixture',NULL,NULL)"), "SQL rejects mismatched operational payload type");
        }
        http.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier,"2") },"Test"));
        await Reject<UnauthorizedAccessException>(() => inspector.Inspect(root.Id,DateTimeOffset.UtcNow,"display",default), "non-editor cannot inspect operational control facts");
        PureChecks();
        var expiredDoc=new KgSourceDocument{SourceId=source.Id,DocumentKey=Guid.NewGuid().ToString("N"),CanonicalUrl="urn:fixture:expired-operational"};
        var expiredVersion=new KgDocumentVersion{DocumentId=expiredDoc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson="{}",ContentHash=KgOntology.Hash("{}"),RetentionDeadline=DateTime.UtcNow.AddDays(-1),RecordedAt=now};
        var expiredProof=new KgEvidenceFragment{DocumentVersionId=expiredVersion.Id,ContentHash=expiredVersion.ContentHash,Locator="expired"};
        kg.AddRange(expiredDoc,expiredVersion,expiredProof,new KgAssertionEvidence{AssertionId=assertion.Id,EvidenceId=expiredProof.Id});await kg.SaveChangesAsync();
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test"));
        var expiredResult=await new KgOperatingEvidence(kg).Check(assertion,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(30),48,default);
        Check(expiredResult.Status=="invalid" && expiredResult.Reasons.Contains("source_content_expired_or_erased"),"expired retention blocks operational use even when another cited source is valid");
        Check(JsonSerializer.Serialize(await inspector.Inspect(root.Id,DateTimeOffset.UtcNow,"display",default)).Contains("source_content_expired_or_erased"),"operational eligibility does not revive expired source content");
        Console.WriteLine("PASS: KG-4.1 versioning, typed operational payloads, source rights, readiness, immutable history and unknown handling, including expired retention.");
    }

    private static void PureChecks()
    {
        void RejectPayload(object p) => Throws(() => KgOperationalValidation.Validate(p));
        KgOperationalValidation.Validate(new KgOpeningSchedule { Pattern="always_open" });
        RejectPayload(new KgOpeningSchedule { Timezone="Invalid/Zone" });
        RejectPayload(new KgOpeningWindow { OwnerEntityId=Guid.NewGuid(), StartMinute=540, EndMinute=540 });
        RejectPayload(new KgOpeningWindow { OwnerEntityId=Guid.NewGuid(), StartMinute=540, EndMinute=600, LastAdmissionMinute=600 });
        RejectPayload(new KgPriceOffer { Item="Ticket", Inclusions="Entry", PriceKind="range", Amount=100 });
        RejectPayload(new KgPriceOffer { Item="Ticket", Inclusions="Entry", Amount=-1 });
        RejectPayload(new KgPriceOffer { Item="Ticket", Inclusions="Entry", Amount=1.001m });
        RejectPayload(new KgPriceOffer { Item="Ticket", Inclusions="Entry", ChargeUnit="people_per_room" });
        RejectPayload(new KgPriceOffer { Item="Ticket", Inclusions="Entry", Basis="planning_estimate" });
        KgOperationalValidation.Validate(new KgPriceOffer { Item="Room", Inclusions="One room, one night", ChargeUnit="per_room_per_night", Amount=500000 });
        RejectPayload(new KgAdmissionPolicy { VisitorAccess="restricted" });
        RejectPayload(new KgEligibilityRule { MinAge=12, MaxAge=5 });
        RejectPayload(new KgEligibilityRule());
        RejectPayload(new KgOperationalStatus { Status="operating", ObservedAt=DateTime.Now });
        RejectPayload(new KgRouteEstimate { Provider="fixture", ProfileVersion="v1", CheckedAt=DateTime.UtcNow,
            FromPositionId=Guid.NewGuid(), ToPositionId=Guid.NewGuid(), Status="routed", DistanceMeters=double.NaN });
        var now = DateTimeOffset.UtcNow;
        var good = new KgFactUseContext(now,now.AddHours(-1),now.AddDays(-1),now.AddDays(1),true,true,true,"supported","sourced",
            true,false,true,true,true,null,TimeSpan.FromDays(1));
        KgOperationalCheck Eval(KgFactUseContext c) => KgFactUsePolicy.Evaluate(c,Guid.NewGuid(),new[] { Guid.NewGuid() },now);
        Check(Eval(good).Status=="valid", "eligible field has explicit bounded validity and reviewed source");
        Check(Eval(good with { ValidTo=null }).Status=="unknown", "missing validity is not infinite");
        Check(Eval(good with { At=now.AddDays(1) }).Status=="invalid", "validity uses exclusive upper bound");
        Check(Eval(good with { HasRefutation=true }).Status=="unknown", "conflicting source blocks use");
        Check(Eval(good with { CheckedAt=now.AddDays(-2) }).Status=="unknown", "stale source does not pass");
        Check(Eval(good with { KnowledgeClass="planning_assumption" }).Status=="unknown", "assumption cannot become sourced fact");
        Check(Eval(good with { Public=false }).Status=="unknown", "control-only candidates cannot become verified public facts");
        Check(Eval(good with { AllowUse=false }).Status=="unknown", "purpose-specific rights required");
        Check(Eval(good with { PolicyExpiresAt=now.AddHours(-1) }).Status=="unknown", "expired policy blocks use");
        Check(Eval(good with { Active=false }).Status=="invalid", "retired entities cannot pass");
        Check(Eval(good with { Reviewed=false }).Status=="unknown", "name/address approval cannot approve operating facts");
        Throws(() => KgOntology.Default.ValidateEntity(new() { TypeCode="OpeningSchedule", ContractVersion="1.0.0" }));
        Console.WriteLine("PASS: KG-4.1 malformed times/prices/rules/routes, explicit unknown and policy boundary cases.");
    }
    private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    private static void Throws(Action action) { try { action(); } catch(ArgumentException) { return; } throw new Exception("Expected argument rejection"); }
    private static async Task Reject<T>(Func<Task> action,string message) where T:Exception
    { try { await action(); } catch(T) { return; } throw new Exception(message); }
}
