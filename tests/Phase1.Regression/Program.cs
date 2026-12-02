using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Hubs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

var resolutionManifest = args.FirstOrDefault(a => a.StartsWith("--resolution-manifest="));
var nhaTrangManifest=args.FirstOrDefault(a=>a.StartsWith("--nha-trang-manifest="));
if(nhaTrangManifest!=null){await NhaTrangCatalogMaintenance.Run(nhaTrangManifest["--nha-trang-manifest=".Length..],args.Contains("--commit-nha-trang"));return;}
if(args.Contains("--ai-generated-schedule-live")){await AiGeneratedScheduleLive.Run(args.Contains("--two-days")?2:1,args.Contains("--with-catalog"));return;}
if(args.Contains("--ai-generated-schedule-checks")){await AiGeneratedScheduleChecks.Run();return;}
if(args.Contains("--nha-trang-estimate-checks")){await NhaTrangEstimateChecks.Run();return;}
if(args.Contains("--shared-time-policy-checks")){await SharedTimePolicyChecks.Run();return;}
if(args.Contains("--shared-place-selection-checks")){SharedPlaceSelectionChecks.Run();return;}
if(args.Contains("--ai-candidate-change-checks")){await AiCandidateChangeChecks.Run();return;}
if(args.Contains("--ai-place-candidate-checks")){await AiPlaceCandidateChecks.Run();return;}
if(args.Contains("--ai-place-quality-ui")){await AiPlaceQualityUiHost.Run();return;}
if(args.Contains("--ai-place-quality-checks")){await AiPlaceQualityChecks.Run();return;}
if(args.Contains("--upload-rate-checks")){await UploadRateChecks.Run();return;}
if(args.Contains("--activity-schedule-sql-checks")){await ActivityScheduleSqlChecks.Run();return;}
if(args.Contains("--ai-save-schema-preview") || args.Contains("--ai-save-schema-apply")){await AiSaveSchemaMaintenance.Run(args.Contains("--ai-save-schema-apply"));return;}
if(args.Contains("--production-readiness-audit")){await ProductionReadinessAudit.Run();return;}
if(args.Contains("--worker-host-checks")){await WorkerHostChecks.Run();return;}
if(args.Contains("--planner-readiness-live")){await PlannerReadinessLiveChecks.Run();return;}
if(args.Contains("--danang-kg-preview")){DanangKnowledgePreview.Run();return;}
if(args.Contains("--ollama-planner-benchmark-live"))
{
    await OllamaPlannerBenchmark.Run(args.Contains("--focus-walk-and-architecture"), args.Contains("--verify-score-contract"));
    return;
}
if(args.Contains("--datanla-evidence-checks")){await DatanlaEvidenceChecks.Run();return;}
if(args.Contains("--address-schedule-checks")){await AddressScheduleChecks.Run();return;}
if(args.Contains("--address-schedule-live")){await AddressScheduleLive.Run();return;}
var marketAddress=args.FirstOrDefault(a=>a.StartsWith("--market-address="));
if(marketAddress!=null){await AddressReviewedProposalMaintenance.Run(marketAddress["--market-address=".Length..],marketOnly:true);return;}
if(args.Contains("--market-catalog-roundtrip")){await AddressCatalogRoundTrip.Run(marketOnly:true);return;}
if(args.Contains("--address-corroboration-checks")){await AddressCorroborationChecks.Run();return;}
if(args.Contains("--address-adapter-checks")){await AddressAdapterChecks.Run();return;}
if(args.Contains("--address-catalog-roundtrip")){await AddressCatalogRoundTrip.Run();return;}
var reviewedAddresses=args.FirstOrDefault(a=>a.StartsWith("--reviewed-addresses="));
if(reviewedAddresses!=null){await AddressReviewedProposalMaintenance.Run(reviewedAddresses["--reviewed-addresses=".Length..]);return;}
if(args.Contains("--address-proposal-form-checks")){await AddressProposalFormChecks.Run();return;}
if(args.Contains("--address-registry-checks")){await AddressRegistryChecks.Run();return;}
if(args.Contains("--address-discovery-checks")){await AddressDiscoveryChecks.Run();return;}
var sourceDiscovery=args.FirstOrDefault(a=>a.StartsWith("--address-discovery="));
if(sourceDiscovery!=null){await AddressDiscoveryMaintenance.Run(sourceDiscovery["--address-discovery=".Length..]);return;}
if(args.Contains("--kind-policy-checks")){KindPolicyChecks.Run();return;}
if(args.Contains("--supplement-difference-checks")){SupplementDifferenceChecks.Run();return;}
var addressEvidence=args.FirstOrDefault(a=>a.StartsWith("--address-evidence="));
if(addressEvidence!=null){await AddressEvidenceMaintenance.Run(addressEvidence["--address-evidence=".Length..]);return;}
if(args.Contains("--phase2-http-checks")){await Phase2HttpChecks.RunAsync();return;}
if(args.Contains("--auto-fill-checks")){await AutoFillChecks.Run();return;}
var autoFillMode=args.FirstOrDefault(a=>a.StartsWith("--auto-fill="));
if(autoFillMode!=null){await AutoFillMaintenance.Run(autoFillMode["--auto-fill=".Length..]);return;}
if(args.Contains("--place-quality-checks")){await PlaceQualityChecks.Run();return;}
var qualityMaintenance=args.FirstOrDefault(a=>a.StartsWith("--place-quality="));
if(qualityMaintenance!=null){await PlaceQualityMaintenance.Run(qualityMaintenance["--place-quality=".Length..]);return;}
var leuleuReview=args.FirstOrDefault(a=>a.StartsWith("--leuleu-review="));
if(leuleuReview!=null){await LeuleuBranchMaintenance.Run(leuleuReview["--leuleu-review=".Length..]);return;}
var anchorQuality=args.FirstOrDefault(a=>a.StartsWith("--anchor-quality="));
if(anchorQuality!=null){await CatalogAnchorQualityMaintenance.Run(anchorQuality["--anchor-quality=".Length..]);return;}
if(args.Contains("--kg653-review-checks")){await SupplementReviewChecks.Run();return;}
var reviewMaintenance=args.FirstOrDefault(a=>a.StartsWith("--kg653-maintenance="));
if(reviewMaintenance!=null){await SupplementReviewMaintenance.Run(reviewMaintenance["--kg653-maintenance=".Length..]);return;}
if(args.Contains("--kg652-staging-checks")){await SupplementStagingChecks.Run();return;}
var supplementMaintenance=args.FirstOrDefault(a=>a.StartsWith("--kg652-maintenance="));
if(supplementMaintenance!=null){await SupplementStagingMaintenance.Run(supplementMaintenance["--kg652-maintenance=".Length..]);return;}
if(args.Contains("--kg65-osm-checks")){await OsmSupplementChecks.Run();return;}
if(args.Contains("--kg65-photon-checks")){await PhotonProviderChecks.Run();return;}
if(args.Contains("--place-discovery-checks") || args.Contains("--place-discovery-live"))
{ await PlaceDiscoveryChecks.Run(args.Contains("--place-discovery-live")); return; }
var osmLive=args.FirstOrDefault(a=>a.StartsWith("--kg65-osm-live="));
var photonLive=args.FirstOrDefault(a=>a.StartsWith("--kg65-photon-live="));
if(photonLive!=null){await OsmSupplementLive.Run(int.Parse(photonLive["--kg65-photon-live=".Length..]),photon:true);return;}
if(osmLive!=null){await OsmSupplementLive.Run(int.Parse(osmLive["--kg65-osm-live=".Length..]),args.Contains("--kg65-osm-alternate"));return;}
if(args.Contains("--kg644-erasure-checks")){await KnowledgeRetentionErasureChecks.Run();return;}
var erasureMaintenance=args.FirstOrDefault(a=>a.StartsWith("--kg644-maintenance="));
if(erasureMaintenance!=null){await KnowledgeRetentionMaintenance.Run(erasureMaintenance["--kg644-maintenance=".Length..],true);return;}
if(args.Contains("--kg643-retention-checks")){await KnowledgeRetentionChecks.Run();return;}
var retentionMaintenance=args.FirstOrDefault(a=>a.StartsWith("--kg643-maintenance="));
if(retentionMaintenance!=null){await KnowledgeRetentionMaintenance.Run(retentionMaintenance["--kg643-maintenance=".Length..]);return;}
var liveSource=args.FirstOrDefault(a=>a.StartsWith("--kg642-live-source="));
if(liveSource!=null){await KnowledgeRecurringLiveRun.Run(liveSource["--kg642-live-source=".Length..]);return;}
if(args.Contains("--kg642-heartbeat-sql-checks")){await KnowledgeHeartbeatSqlChecks.Run();return;}
if(args.Contains("--kg642-scheduler-checks")){await KnowledgeRecurringChecks.Run();return;}
var scheduleMaintenance=args.FirstOrDefault(a=>a.StartsWith("--kg642-maintenance="));
if(scheduleMaintenance!=null){await KnowledgeRecurringMaintenance.Run(scheduleMaintenance["--kg642-maintenance=".Length..]);return;}
var opsTriage=args.FirstOrDefault(a=>a.StartsWith("--kg64-triage="));
if(opsTriage!=null){await KnowledgeOperationsTriage.Run(opsTriage["--kg64-triage=".Length..]);return;}
if(args.Contains("--kg64-operations-checks")){await KnowledgeOperationsChecks.Run();return;}
if(args.Contains("--kg64-operations-live")){await KnowledgeOperationsChecks.Live();return;}
if(args.Contains("--recovery-checks")){await PlannerRecoveryChecks.Run();return;}
if(args.Contains("--recovery-live-checks")){await PlannerRecoveryLiveChecks.Run();return;}
if(args.Contains("--experience-checks")){await TravelExperienceChecks.Run();return;}
var experienceMode=args.FirstOrDefault(a=>a.StartsWith("--dalat-experiences="));
if(experienceMode!=null)
{
    var ids = args.FirstOrDefault(a=>a.StartsWith("--experience-catalog-ids="))?["--experience-catalog-ids=".Length..];
    await TravelExperienceMaintenance.Run(experienceMode["--dalat-experiences=".Length..], ids?.Split(',').Select(int.Parse).ToArray());
    return;
}
if(args.Contains("--scheduler-decision-checks")){await SchedulerDecisionChecks.Run();return;}
var trip61Replay=args.FirstOrDefault(a=>a.StartsWith("--trip61-replay="));
if(trip61Replay!=null){await Trip61ReplayChecks.Run(trip61Replay["--trip61-replay=".Length..]);return;}
if(args.Contains("--kg63-qualified-checks")){await KnowledgeQualifiedIdentityChecks.Run();return;}
var readinessMode=args.FirstOrDefault(a=>a.StartsWith("--kg63-readiness="));
if(readinessMode!=null){await KnowledgeReadinessMaintenance.Run(readinessMode["--kg63-readiness=".Length..]);return;}
if(args.Contains("--kg63-decision-checks")){await KnowledgeDecisionChecks.Run();return;}
if(args.Contains("--kg63-publication-checks")){await KnowledgeControlledPublicationChecks.Run();return;}
var controlledMode=args.FirstOrDefault(a=>a.StartsWith("--kg63-publication="));
if(controlledMode!=null){await KnowledgeControlledPublicationMaintenance.Run(controlledMode["--kg63-publication=".Length..]);return;}
var decisionMode=args.FirstOrDefault(a=>a.StartsWith("--kg63-maintenance="));
if(decisionMode!=null){await KnowledgeDecisionMaintenance.Run(decisionMode["--kg63-maintenance=".Length..]);return;}
if(args.Contains("--kg61-update-checks")){await KnowledgeSourceUpdateChecks.Run();return;}
var sourceUpdateMode=args.FirstOrDefault(a=>a.StartsWith("--kg61-maintenance="));
if(sourceUpdateMode!=null){await KnowledgeSourceUpdateMaintenance.Run(sourceUpdateMode["--kg61-maintenance=".Length..]);return;}
if(args.Contains("--kg53-snapshot-checks")){await PlanSnapshotChecks.Run();return;}
if(args.Contains("--kg53-schema-preview")||args.Contains("--kg53-schema-apply")){await PlanSnapshotSqlChecks.Run(args.Contains("--kg53-schema-apply"));return;}
if(args.Contains("--kg5-candidate-checks")){await KnowledgeCandidateChecks.Run();return;}
if(args.Contains("--kg52-identity-checks")){await KnowledgeIdentityProjectionChecks.Run();return;}
if(args.Contains("--kg52-verify-write")){await KnowledgeIdentityProjectionMaintenance.VerifyExistingWrite();return;}
if(args.Contains("--kg5-live-readonly")){await KnowledgeCandidateChecks.LiveReadOnly();return;}
if(args.Contains("--kg52-live-rank")){await KnowledgeCandidateChecks.LiveReadOnly(true);return;}
if(args.Contains("--trip51-live-readonly")){await KnowledgeCandidateChecks.LiveReadOnly(trip51:true);return;}
if(args.Contains("--kg52-projection-preview") || args.Contains("--kg52-projection-commit"))
{await KnowledgeIdentityProjectionMaintenance.Run(args.Contains("--kg52-projection-commit"));return;}
var transportManifest = args.FirstOrDefault(a => a.StartsWith("--transport-sample-manifest="));
if (transportManifest != null) { await CatalogTransportSampleMaintenance.Run(transportManifest["--transport-sample-manifest=".Length..],args.Contains("--commit-transport-sample")); return; }
if (resolutionManifest != null) { await CatalogFinalResolutionMaintenance.Run(resolutionManifest["--resolution-manifest=".Length..], args.Contains("--commit-resolution")); return; }
var enrichmentManifest = args.FirstOrDefault(a => a.StartsWith("--enrichment-manifest="));
if (enrichmentManifest != null) { await CatalogEnrichmentMaintenance.Run(enrichmentManifest["--enrichment-manifest=".Length..], args.Contains("--commit-enrichment")); return; }
var reviewedManifest = args.FirstOrDefault(a => a.StartsWith("--review-manifest="));
if (reviewedManifest != null) { await CatalogReviewedBatchMaintenance.Run(reviewedManifest["--review-manifest=".Length..], args.Contains("--commit-reviewed-catalog")); return; }
if (args.Contains("--estimate-checks")) { await TripEstimateChecks.Run(args.FirstOrDefault(a => a.StartsWith("--estimate-fixture="))?["--estimate-fixture=".Length..]); return; }
if (args.Contains("--planning-place-checks")) { await PlannerPlaceBindingChecks.Run(args.FirstOrDefault(a => a.StartsWith("--planning-fixture="))?["--planning-fixture=".Length..]); return; }
if (args.Contains("--kg4-ui-fixture")) { await KnowledgeAcceptanceUi.RunServer(); return; }
if (args.Contains("--kg4-acceptance-checks")) { await KnowledgeAcceptanceUi.Check(); return; }
if (args.Contains("--kg-sql-checks")) { await KnowledgeGraphChecks.RunSqlAsync(); return; }
if (args.Contains("--kg3-live-preview")) { await KnowledgePublicationLivePreview.Run(); return; }
if (args.Contains("--kg-checks")) { await KnowledgeGraphChecks.RunAsync(); return; }
if (args.Contains("--kg4-checks")) { await KnowledgeOperationalChecks.Run(); return; }
if (args.Contains("--kg42-checks")) { await KnowledgeCalendarChecks.RunAsync(); return; }
if (args.Contains("--kg43-contract-checks")) { await KnowledgePricingContractChecks.Run(); return; }
if (args.Contains("--kg43-price-checks")) { await KnowledgePriceCalculationChecks.Run(); return; }
if (args.Contains("--kg43-budget-checks")) { KnowledgeBudgetChecks.Run(); return; }
if (args.Contains("--kg43-review-checks")) { await KnowledgePricingReviewChecks.Run(); return; }
if (args.Contains("--kg43-intake-checks")) { await KnowledgePricingIntakeChecks.Run(); return; }
if (args.Contains("--kg44-checks")) { await KnowledgeRoutingChecks.Run(); return; }
if (args.Contains("--kg45-checks")) { await KnowledgePlannerChecks.Run(); return; }
if (args.Contains("--kg-reference-checks")) { await KnowledgeReferenceChecks.Run(); return; }
if (args.Contains("--curated-checks")) { CuratedPlannerChecks.Run(); return; }
if (args.Contains("--kg2-checks")) { await KnowledgeIngestionChecks.RunAsync(); return; }
if (args.Contains("--place-name-checks")) { await PlaceNameSearchChecks.RunAsync(); return; }
if (args.Contains("--catalog-checks"))
{
    await TravelMapChecks.RunAsync();
    AutomaticRouteChecks.Run();
    await LocationCatalogChecks.RunAsync();
    await PlaceNameSearchChecks.RunAsync();
    return;
}

if (args.Contains("--routes-live"))
{
    var liveRouteServices = new ServiceCollection();
    liveRouteServices.AddHttpClient();
    liveRouteServices.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    liveRouteServices.AddSingleton<TravelMapService>();
    liveRouteServices.AddSingleton<AutomaticDalatRoutes>();
    using var liveRouteProvider = liveRouteServices.BuildServiceProvider();
    var request = new AiItineraryRequest { Destination = "Đà Lạt", NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "11:00", DepartureTime = "10:00", CheckInTime = "14:00", CheckOutTime = "12:00" };
    var context = await liveRouteProvider.GetRequiredService<AutomaticDalatRoutes>().Prepare(request);
    var plan = CuratedDalatPlanner.Plan(request, context);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { plan.PlanningMethod, plan.Warnings, Routes = context?.Minutes.Count, Hours = context?.Hours.Count,
        Days = plan.Days.Select(d => new { d.DayNumber, Visits = d.Destinations.Where(p => p.ActivityType == "visit").Select(p => new { p.LocationName, p.ExpectedArrivalTime, p.Notes }) }) }));
    return;
}

if (args.Contains("--ollama-live"))
{
    var liveConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["AI:Provider"] = "Ollama", ["Ollama:Model"] = "qwen2.5:7b"
    }).Build();
    using var liveClient = new HttpClient { Timeout = TimeSpan.FromMinutes(6) };
    using var liveCache = new AiGenerationCache();
    var liveService = new GeminiService(liveClient, liveConfig, liveCache);
    var liveRequest = new AiItineraryRequest
    {
        Destination = "Đà Nẵng", NumberOfDays = 3, NumberOfPeople = 2, Budget = 5000000
    };
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var trip = await liveService.GenerateItineraryAsync(liveRequest);
    Console.WriteLine($"Uncached generation: {watch.Elapsed.TotalSeconds:F1} seconds");
    watch.Restart();
    await liveService.GenerateItineraryAsync(liveRequest);
    Console.WriteLine($"Cached generation: {watch.Elapsed.TotalMilliseconds:F1} ms");
    if (trip?.Days.Count != 3 || !trip.Days.Select(d => d.DayNumber).SequenceEqual(new[] { 1, 2, 3 }))
        throw new Exception("Live model returned incorrect days");
    Console.WriteLine(trip.Days[0].Destinations[0].Notes);
    Console.WriteLine($"PASS: Live qwen2.5:7b returned {trip.Days.Count} consecutive days, {trip.Days.Sum(d => d.Destinations.Count)} destinations.");
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine($"PASS: {message}");
}

static async Task Reject<T>(Func<Task> action, string message) where T : Exception
{
    try { await action(); }
    catch (T) { Console.WriteLine($"PASS: {message}"); return; }
    throw new Exception(message);
}

var options = new DbContextOptionsBuilder<TravelPlannerDbContext>()
    .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
await using var db = new TravelPlannerDbContext(options);
var users = Enumerable.Range(1, 4).Select(id => new User
{
    UserId = id, Username = $"user{id}", Email = $"user{id}@example.com", PasswordHash = "test"
});
db.Users.AddRange(users);
db.Itineraries.Add(new Itinerary { ItineraryId = 10, OwnerId = 1, Title = "Private trip", IsPublic = false });
db.ItineraryMembers.AddRange(
    new ItineraryMember { ItineraryId = 10, UserId = 2, Role = "Member", Status = "Pending" },
    new ItineraryMember { ItineraryId = 10, UserId = 3, Role = "Member", Status = "Accepted" });
await db.SaveChangesAsync();

var configuration = new ConfigurationBuilder().AddInMemoryCollection(
    new Dictionary<string, string?> { ["Gemini:ApiKey"] = "unused-test-key" }).Build();
using var http = new HttpClient();
var itineraryService = new ItineraryService(db, configuration,
    new GeminiService(http, configuration), new WeatherService(http));
var services = new ServiceCollection();
services.AddLogging();
services.AddSignalR();
using var provider = services.BuildServiceProvider();
var memberService = new ItineraryMemberService(db, provider.GetRequiredService<IHubContext<NotificationHub>>());

var fullRoute = typeof(ItinerariesController).GetMethod("GetFullItinerary")!
    .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single();
Check(fullRoute.Template == "full/{id}", "Full itinerary has an explicit GET route");
Check(await itineraryService.GetFullItineraryAsync(10, 1) != null, "Owner can read full itinerary");
Check(await itineraryService.GetFullItineraryAsync(10, 3) != null, "Accepted member can read full itinerary");
await Reject<UnauthorizedAccessException>(() => itineraryService.GetFullItineraryAsync(10, 2), "Pending invite cannot read private itinerary");
await Reject<UnauthorizedAccessException>(() => itineraryService.GetFullItineraryAsync(10, 4), "Outsider cannot read private itinerary");

var controller = new ItineraryMembersController(memberService, itineraryService);
controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
Check(await controller.DeclineInvite(10) is UnauthorizedResult, "Decline requires a user identity");
controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
    new[] { new Claim(ClaimTypes.NameIdentifier, "4") }, "test"));
await Reject<KeyNotFoundException>(async () => { await controller.DeclineInvite(10); }, "Outsider cannot decline another user's invitation");
Check(await db.ItineraryMembers.AnyAsync(m => m.UserId == 2), "Outsider attempt preserves the invitation");
await Reject<InvalidOperationException>(() => memberService.DeclineInviteAsync(10, 3), "Accepted member cannot decline as a pending invite");
controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
    new[] { new Claim(ClaimTypes.NameIdentifier, "2") }, "test"));
Check(await controller.DeclineInvite(10) is OkObjectResult, "Invitee can decline their pending invitation");
Check(!await db.ItineraryMembers.AnyAsync(m => m.UserId == 2), "Decline removes the pending membership");
Check(!(await memberService.GetMyInvitationsAsync(2)).Any(), "Declined invitation disappears from pending list");
Check(!await itineraryService.HasAccessAsync(10, 2), "Declined invite does not grant trip access");
await Reject<KeyNotFoundException>(() => memberService.AcceptInviteAsync(10, 2), "Old invitation cannot be accepted after declining");
await memberService.InviteMemberAsync(new InviteRequest { ItineraryId = 10, InviteeUserId = 2 }, 1, "user1");
Check(await db.ItineraryMembers.AnyAsync(m => m.UserId == 2 && m.Status == "Pending"), "Declined user can be invited again without duplicate key errors");
Console.WriteLine("Phase 1 API regression checks passed.");
await Phase2Checks.RunAsync();
await Phase2HttpChecks.RunAsync();
await OllamaChecks.RunAsync();
CuratedPlannerChecks.Run();
await TravelMapChecks.RunAsync();
AutomaticRouteChecks.Run();
await GooglePlacesChecks.RunAsync();
await LocationCatalogChecks.RunAsync();
await KnowledgeGraphChecks.RunAsync();
await KnowledgeOperationalChecks.Run();
await KnowledgeCalendarChecks.RunAsync();
await KnowledgePricingContractChecks.Run();
await KnowledgePriceCalculationChecks.Run();
KnowledgeBudgetChecks.Run();
await KnowledgePricingReviewChecks.Run();
await KnowledgePricingIntakeChecks.Run();
await KnowledgeRoutingChecks.Run();
await KnowledgePlannerChecks.Run();
await KnowledgeReferenceChecks.Run();
await KnowledgeIngestionChecks.RunAsync();
await PlaceNameSearchChecks.RunAsync();
