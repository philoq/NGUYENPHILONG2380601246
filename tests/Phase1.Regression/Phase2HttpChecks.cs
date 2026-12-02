using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Helpers;
using TravelPlannerAPI.Hubs;
using TravelPlannerAPI.Middlewares;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.KnowledgeGraph;

internal static class Phase2HttpChecks
{
    public static async Task RunAsync()
    {
        var uploadRoot = Path.GetFullPath(Path.Combine("tmp", "http-uploads-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(uploadRoot);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", WebRootPath = uploadRoot });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
        builder.Configuration["Jwt:Key"] = "IsolatedRegressionKeyForJwtValidation123456789!";
        builder.Configuration["Gemini:ApiKey"] = "unused-test-key";
        builder.Configuration["TravelMaps:AutomaticEnabled"] = "false";
        builder.Configuration["Catalog:EditorUserIds:0"] = "1";
        builder.Configuration["KnowledgeGraph:IngestionEnabled"] = "false"; // HTTP tests never contact public sources.
        builder.Configuration["KnowledgeGraph:SupplementalPhoton:Enabled"] = "false";
        builder.Configuration["KnowledgeGraph:AddressDiscovery:Schedule:Enabled"] = "false";
        var databaseName = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<TravelPlannerDbContext>(options => options.UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        builder.Services.AddDbContext<KnowledgeGraphDbContext>(options => options.UseInMemoryDatabase("kg-" + databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        builder.Services.ConfigureJwt(builder.Configuration);
        builder.Services.ConfigureCors(builder.Configuration, isDevelopment: true);
        builder.Services.AddApplicationServices();
        builder.Configuration["TrafficLimits:LoginPerMinute"] = "1000";
        builder.Configuration["TrafficLimits:RegistrationPerMinute"] = "1000";
        builder.Configuration["TrafficLimits:GenerationPerMinute"] = "1000";
        builder.Configuration["TrafficLimits:UploadsPerMinute"] = "1000";
        builder.Services.ConfigureTrafficProtection(builder.Configuration);
        builder.Services.AddSingleton<TimeProvider>(new AiSaveHttpChecks.TestClock());
        builder.Services.AddControllers().AddApplicationPart(typeof(UsersController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();
        await using var app = builder.Build();
        app.UseMiddleware<GlobalExceptionMiddleware>();
        app.UseSwagger();
        app.UseRouting();
        app.UseCors("Web");
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        app.MapHub<ItineraryHub>("/itineraryHub", o => o.CloseOnAuthenticationExpiration = true);
        app.MapHub<LocationHub>("/locationHub", o => o.CloseOnAuthenticationExpiration = true);
        app.MapHub<PostHub>("/postHub", o => o.CloseOnAuthenticationExpiration = true);
        app.MapHub<NotificationHub>("/notificationHub", o => o.CloseOnAuthenticationExpiration = true);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var hash = SecurityHelper.HashPassword("TestPassword123!");
            db.Users.AddRange(new User { UserId = 1, Username = "owner", Email = "owner@example.com", PasswordHash = hash },
                new User { UserId = 2, Username = "outsider", Email = "outsider@example.com", PasswordHash = hash });
            db.Itineraries.Add(new Itinerary { ItineraryId = 10, OwnerId = 1, Title = "Trip", IsPublic = true });
            await db.SaveChangesAsync();
        }
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
            using (var swagger = await client.GetAsync("/swagger/v1/swagger.json"))
            {
                var document = await swagger.Content.ReadAsStringAsync();
                Assert(swagger.IsSuccessStatusCode && document.Contains("/api/Users/upload-avatar"),
                    "Swagger generates all operations including avatar upload");
            }
            await Expect(client.GetAsync("/api/Users"), HttpStatusCode.Unauthorized, "Anonymous account list is 401");
            await Expect(client.GetAsync("/api/admin/ai/configuration"),HttpStatusCode.Unauthorized,"Anonymous admin AI configuration is 401");
            using(var request=new HttpRequestMessage(HttpMethod.Options,"/api/location-catalog/capabilities"))
            {
                request.Headers.Add("Origin","http://localhost:3002");request.Headers.Add("Access-Control-Request-Method","GET");request.Headers.Add("Access-Control-Request-Headers","authorization");
                using var response=await client.SendAsync(request);
                Assert(response.IsSuccessStatusCode&&response.Headers.GetValues("Access-Control-Allow-Origin").Single()=="http://localhost:3002","Admin portal preflight permits authenticated requests from port 3002");
            }
            await Expect(client.GetAsync("/api/knowledge-graph/quality/address-discovery/schedule"),HttpStatusCode.Unauthorized,"Anonymous address schedule is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/planner-readiness"), HttpStatusCode.Unauthorized, "Anonymous planner readiness is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/updates/preview"),HttpStatusCode.Unauthorized,"Anonymous source-update preview is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/updates/operations"),HttpStatusCode.Unauthorized,"Anonymous operations overview is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/updates/retention/preview"),HttpStatusCode.Unauthorized,"Anonymous retention preview is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/supplemental/osm/source"),HttpStatusCode.Unauthorized,"Anonymous supplemental source access is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/supplemental/osm/staging"),HttpStatusCode.Unauthorized,"Anonymous supplemental staging access is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/supplemental/osm/proposals/11111111-1111-1111-1111-111111111111/review-preview"),HttpStatusCode.Unauthorized,"Anonymous field review is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/updates/decision-preview"),HttpStatusCode.Unauthorized,"Anonymous decision preview is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/updates/publication-preview"),HttpStatusCode.Unauthorized,"Anonymous controlled publication preview is 401");
            await Expect(client.GetAsync("/api/itineraries/10/plan-snapshots"),HttpStatusCode.Unauthorized,"Anonymous snapshot history is 401");
            await Expect(client.GetAsync("/api/travel-maps/search?query=Dalat"), HttpStatusCode.Unauthorized, "Anonymous map lookup is 401");
            await Expect(client.GetAsync("/api/places/search?query=Dalat"), HttpStatusCode.Unauthorized, "Anonymous Google Places lookup is 401");
            await Expect(client.GetAsync("/api/location-catalog/entries"), HttpStatusCode.Unauthorized, "Anonymous catalog administration is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/contract"), HttpStatusCode.Unauthorized, "Anonymous KG contract access is 401");
            await Expect(client.GetAsync("/api/knowledge-graph/ingestion/source"), HttpStatusCode.Unauthorized, "Anonymous ingestion administration is 401");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/publication/preview", new[] { Guid.NewGuid() }), HttpStatusCode.Unauthorized, "Anonymous KG publication preview is 401");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/publication/publish", new { items = Array.Empty<object>(), note = "test" }), HttpStatusCode.Unauthorized, "Anonymous KG publication is 401");
            await Expect(client.PostAsync("/api/knowledge-graph/publication/sync", null), HttpStatusCode.Unauthorized, "Anonymous KG projection retry is 401");
            await Expect(client.PostAsync("/api/knowledge-graph/ingestion/reprocess", null), HttpStatusCode.Unauthorized, "Anonymous source reprocessing is 401");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/bridge", new { commit = true }), HttpStatusCode.Unauthorized, "Anonymous KG import is 401");
            await Expect(client.DeleteAsync("/api/Users/1"), HttpStatusCode.Unauthorized, "Anonymous deletion is 401");
            await Expect(client.PostAsJsonAsync("/api/AiItinerary/save", new { }), HttpStatusCode.Unauthorized, "Anonymous AI save is 401");
            foreach (var hub in new[] { "itineraryHub", "locationHub", "postHub", "notificationHub" })
                await Expect(client.PostAsync($"/{hub}/negotiate?negotiateVersion=1", null), HttpStatusCode.Unauthorized, $"Anonymous {hub} negotiate is 401");
            await Expect(client.GetAsync("/api/Users?access_token=invalid"), HttpStatusCode.Unauthorized, "REST rejects query-string bearer tokens");
            await Expect(client.PostAsJsonAsync("/api/Users/register", new { Username = "short", Email = "short@example.com", PasswordHash = "short" }), HttpStatusCode.BadRequest, "Registration validates password length over HTTP");
            await Expect(client.PostAsJsonAsync("/api/Users/register", new { UserId = 999, Username = "newuser", Email = "new@example.com", PasswordHash = "TestPassword123!" }), HttpStatusCode.OK, "Registration wire format remains compatible");
            var login = await client.PostAsJsonAsync("/api/Users/login", new { Username = "owner", PasswordHash = "TestPassword123!" });
            login.EnsureSuccessStatusCode();
            using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            var ownerToken = loginJson.RootElement.GetProperty("token").GetString()!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            await UploadRateChecks.CheckControllerHttp(app.Services, client, uploadRoot);
            await Expect(client.GetAsync("/api/knowledge-graph/supplemental/osm/source?provider=photon"),HttpStatusCode.OK,"Editor can inspect registered Photon provider without fetching source");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/supplemental/osm/preview",new{CatalogId=1,Provider="https://evil.test"}),HttpStatusCode.BadRequest,"HTTP request rejects unregistered provider before source access");
            await Expect(client.GetAsync("/api/knowledge-graph/contract"), HttpStatusCode.OK, "Catalog editor can inspect KG contract");
            await Expect(client.GetAsync("/api/knowledge-graph/ingestion/source"), HttpStatusCode.OK, "Editor can inspect collection scope and license");
            await Expect(client.GetAsync("/api/knowledge-graph/ingestion/staging"), HttpStatusCode.OK, "Editor can inspect source staging queue");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/publication/preview", Array.Empty<Guid>()), HttpStatusCode.BadRequest, "Editor publication requires a bounded nonempty selection");
            var syncResponse = await client.PostAsync("/api/knowledge-graph/publication/sync", null);
            syncResponse.EnsureSuccessStatusCode();
            using (var syncJson = JsonDocument.Parse(await syncResponse.Content.ReadAsStringAsync()))
                if (!syncJson.RootElement.GetProperty("succeeded").GetBoolean()) throw new Exception("Editor KG projection retry failed");
            Console.WriteLine("PASS: Editor can retry KG projection through HTTP");
            await Expect(client.PostAsJsonAsync("/api/location-catalog/import", new { commit = true, items = new[] { new {
                name = "HTTP sync fixture", city = "Đà Lạt", kind = "transport", sourceUrl = "https://example.org/test-place",
                sourceReviewedOn = DateOnly.FromDateTime(DateTime.UtcNow), verificationScope = "name_only", aliases = Array.Empty<string>() } } }),
                HttpStatusCode.OK, "Editor can create review fixture");
            using (var entriesJson = JsonDocument.Parse(await client.GetStringAsync("/api/location-catalog/entries")))
            {
                var fixture = entriesJson.RootElement.EnumerateArray().Single(e => e.GetProperty("draft").GetProperty("name").GetString() == "HTTP sync fixture");
                var reviewed = await client.PostAsJsonAsync($"/api/location-catalog/entries/{fixture.GetProperty("id").GetInt32()}/review",
                    new { revision = fixture.GetProperty("revision").GetString(), action = "approve", note = "HTTP fixture source review" });
                reviewed.EnsureSuccessStatusCode();
                using var reviewJson = JsonDocument.Parse(await reviewed.Content.ReadAsStringAsync());
                if (!reviewJson.RootElement.GetProperty("sync").GetProperty("succeeded").GetBoolean()) throw new Exception("Catalog review did not automatically sync through DI");
                using var foundJson = JsonDocument.Parse(await client.GetStringAsync("/api/knowledge-graph/entities?query=HTTP%20sync%20fixture"));
                if (!foundJson.RootElement.EnumerateArray().Any(e => e.GetProperty("name").GetString() == "HTTP sync fixture")) throw new Exception("Automatically synced review missing from KG HTTP search");
            }
            Console.WriteLine("PASS: Catalog review automatically updates KG HTTP search through production service registration");
            await Expect(client.PostAsJsonAsync("/api/knowledge-graph/ingestion/jobs", new { limit = 30 }), HttpStatusCode.BadRequest, "Disabled collector cannot schedule network work");
            var kgPreview = await client.PostAsJsonAsync("/api/knowledge-graph/bridge", new { commit = false });
            kgPreview.EnsureSuccessStatusCode();
            using (var kgPreviewJson = JsonDocument.Parse(await kgPreview.Content.ReadAsStringAsync()))
                await Expect(client.PostAsJsonAsync("/api/knowledge-graph/bridge", new { commit = true, previewHash = kgPreviewJson.RootElement.GetProperty("preview").GetProperty("previewHash").GetString() }), HttpStatusCode.OK, "Editor KG preview hash authorizes exactly the reviewed input");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10, InviteeIdOrUsername = "outsider" }),
                HttpStatusCode.OK, "Web invitation resolves an existing username");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10, InviteeUserId = 3 }),
                HttpStatusCode.OK, "Selected user invitation accepts the canonical ID");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10, InviteeIdOrUsername = "missing-user" }),
                HttpStatusCode.NotFound, "Unknown invitee returns 404");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10 }),
                HttpStatusCode.BadRequest, "Missing invitation target returns 400 rather than looking up ID zero");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10, InviteeIdOrUsername = "owner" }),
                HttpStatusCode.BadRequest, "Username invitation still prevents self-invites");
            await Expect(client.PostAsJsonAsync("/api/ItineraryMembers/invite", new { ItineraryId = 10, InviteeIdOrUsername = "outsider" }),
                HttpStatusCode.BadRequest, "Repeated web invitation does not create a duplicate membership");
            var list = await client.GetStringAsync("/api/Users");
            Assert(!list.Contains("password", StringComparison.OrdinalIgnoreCase), "Authenticated list contains no password hashes");
            await Expect(client.PutAsJsonAsync("/api/Users/2", new { FullName = "Hacked" }), HttpStatusCode.Forbidden, "Cross-account update is 403 over HTTP");
            await Expect(client.DeleteAsync("/api/Users/2"), HttpStatusCode.Forbidden, "Cross-account deletion is 403 over HTTP");
            await Expect(client.PutAsJsonAsync("/api/Users/1", new { FullName = "Safe Name", IsHost = true, PasswordHash = "Hacked" }), HttpStatusCode.NoContent, "Own update accepts only profile fields");
            var detailedNotes = new string('x', 700);
            await Expect(client.PostAsJsonAsync("/api/AiItinerary/save", new { OwnerId = 2, StartDate = "2026-11-01", GeneratedData = new { Title = "HTTP AI", Days = new[] { new { DayNumber = 1, Destinations = new[] { new { LocationName = "AI test location", Address = "Đà Nẵng", ExpectedArrivalTime = "09:30", Notes = detailedNotes, CostEstimation = 250000 } } } } } }), HttpStatusCode.OK, "AI save succeeds over authenticated HTTP");
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
                var owner = await db.Users.FindAsync(1);
                Assert(owner!.FullName == "Safe Name" && !owner.IsHost && SecurityHelper.VerifyPassword("TestPassword123!", owner.PasswordHash), "Overposted role and password are ignored");
                Assert((await db.Itineraries.SingleAsync(i => i.Title == "HTTP AI")).OwnerId == 1, "AI over HTTP uses JWT owner rather than request owner");
                var savedTrip = await db.Itineraries.SingleAsync(i => i.Title == "HTTP AI");
                Assert(savedTrip.StartDate == new DateOnly(2026, 11, 1), "AI save preserves selected start date");
                var savedDay = await db.ItineraryDays.SingleAsync(d => d.ItineraryId == savedTrip.ItineraryId);
                var savedDestination = await db.ItineraryDestinations.SingleAsync(d => d.DayId == savedDay.DayId);
                Assert(savedDestination.Notes!.StartsWith(detailedNotes + "\nĐối chiếu địa điểm:", StringComparison.Ordinal) && savedDestination.Notes.Contains("Thiếu điểm đến đầu vào") && savedDestination.CostEstimation == 250000 && savedDestination.ExpectedArrivalTime == new TimeOnly(9, 30), "AI save preserves detailed notes, adds server quality warning, and preserves cost and arrival time");
                Assert(!await db.Users.AnyAsync(u => u.UserId == 999), "Registration cannot assign its own user ID");
            }
            await CheckWebSocket(address, ownerToken, false);
            using (var plannedResponse = await client.PostAsJsonAsync("/api/AiItinerary/generate", new
            {
                Destination = "Đà Lạt", NumberOfDays = 3, NumberOfPeople = 2,
                Transport = "motorbike", Pace = "balanced", Preferences = "thiên nhiên", Budget = 5000000,
                AccommodationGooglePlaceId = "ChIJ_TestSelection"
            }))
            {
                Assert(plannedResponse.IsSuccessStatusCode, "Curated Dalat generation works through authenticated API without Ollama");
                using var planJson = JsonDocument.Parse(await plannedResponse.Content.ReadAsStringAsync());
                Assert(planJson.RootElement.GetProperty("days").GetArrayLength() == 3, "Curated API returns three days");
                Assert(planJson.RootElement.GetProperty("googlePlaceReferences")[0].GetProperty("placeId").GetString() == "ChIJ_TestSelection", "Generation preserves selected Google Place ID");
                await Expect(client.PostAsJsonAsync("/api/AiItinerary/save", new { StartDate = "2026-11-01", GeneratedData = planJson.RootElement }),
                    HttpStatusCode.OK, "Curated plan with sources, meals and detailed notes can be saved");
                using var savedScope = app.Services.CreateScope();
                var savedDb = savedScope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
                var curatedTrip = await savedDb.Itineraries.SingleAsync(t => t.Title == "Đà Lạt 3 ngày · 2 người");
                Assert(planJson.RootElement.TryGetProperty("generationReceipt",out var receipt) && receipt.GetString()!.Length>100 &&
                    await savedDb.PlanSnapshots.CountAsync(s=>s.ItineraryId==curatedTrip.ItineraryId)==2,"HTTP generation/save preserves both authenticated snapshot stages");
                using var historyResponse=await client.GetAsync($"/api/itineraries/{curatedTrip.ItineraryId}/plan-snapshots");
                Assert(historyResponse.IsSuccessStatusCode && !(await historyResponse.Content.ReadAsStringAsync()).Contains("payloadJson"),"owner reads snapshot history without raw source payload");
                var curatedDays = await savedDb.ItineraryDays.Where(d => d.ItineraryId == curatedTrip.ItineraryId).Select(d => d.DayId).ToListAsync();
                var storedPoints = await savedDb.ItineraryDestinations.Where(d => curatedDays.Contains(d.DayId)).ToListAsync();
                Assert(storedPoints.Any(d => d.Notes!.Contains("query_place_id=ChIJ_TestSelection")), "Saving retains Google reference without copying Google place content");
                var plannedVisits = planJson.RootElement.GetProperty("days").EnumerateArray()
                    .SelectMany(d => d.GetProperty("destinations").EnumerateArray()).Count(d => d.GetProperty("activityType").GetString() == "visit");
                Assert(plannedVisits > 0 && storedPoints.Count(d => d.CostEstimation == null && d.Notes!.Contains("Nguồn địa danh:")) == plannedVisits,
                    "Saving retains every scheduled attraction with unknown price; hotel logistics may reduce visit count");
                Assert(storedPoints.Count(d => d.CostEstimation == 100000) == 3,
                    "Saving keeps breakfast price free of unverified transport charges");
            }
            var outsiderLogin = await client.PostAsJsonAsync("/api/Users/login", new { Username = "outsider", PasswordHash = "TestPassword123!" });
            using var outsiderJson = JsonDocument.Parse(await outsiderLogin.Content.ReadAsStringAsync());
            using (var ordinaryClient = new HttpClient { BaseAddress = client.BaseAddress })
            {
                ordinaryClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderJson.RootElement.GetProperty("token").GetString());
                await Expect(ordinaryClient.GetAsync("/api/location-catalog/entries"), HttpStatusCode.Forbidden, "Ordinary account cannot manage shared catalog");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/entities"), HttpStatusCode.Forbidden, "Ordinary account cannot read control KG records");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/ingestion/staging"), HttpStatusCode.Forbidden, "Ordinary account cannot read extracted source queue");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/publication/preview", new[] { Guid.NewGuid() }), HttpStatusCode.Forbidden, "Ordinary account cannot preview publication");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/publication/publish", new { items = Array.Empty<object>(), note = "test" }), HttpStatusCode.Forbidden, "Ordinary account cannot publish KG candidates");
                await Expect(ordinaryClient.PostAsync("/api/knowledge-graph/publication/sync", null), HttpStatusCode.Forbidden, "Ordinary account cannot retry projection");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/preview"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect source-update previews");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/operations"),HttpStatusCode.Forbidden,"Ordinary account cannot read operations metadata");
                await Expect(ordinaryClient.GetAsync("/api/admin/ai/configuration"),HttpStatusCode.Forbidden,"Ordinary account cannot read admin AI configuration");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/schedule"),HttpStatusCode.Forbidden,"Ordinary account cannot read address schedule");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/planner-readiness"), HttpStatusCode.Forbidden, "Ordinary account cannot read planner readiness");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/retention/preview"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect retention references");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/supplemental/osm/targets"),HttpStatusCode.Forbidden,"Ordinary account cannot list supplemental source targets");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/supplemental/osm/preview",new{CatalogId=1}),HttpStatusCode.Forbidden,"Ordinary account cannot trigger supplemental source fetch");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/supplemental/osm/preview",new{CatalogId=1,Provider="photon"}),HttpStatusCode.Forbidden,"Ordinary account cannot trigger Photon source fetch");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/supplemental/osm/staging",new{CatalogId=1,Token=new string('A',64)}),HttpStatusCode.Forbidden,"Ordinary account cannot stage Photon data");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/supplemental/osm/staging"),HttpStatusCode.Forbidden,"Ordinary account cannot read supplemental staging history");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/supplemental/osm/field-decisions",new{ProposalId=Guid.NewGuid(),Token=new string('A',64),Fields=new[]{new{Field="photon.street",Action="accept"}},Note="test"}),HttpStatusCode.Forbidden,"Ordinary account cannot approve Photon fields");
                await Expect(ordinaryClient.GetAsync("/api/location-catalog/entries/34/supplemental-fields"),HttpStatusCode.Forbidden,"Internal supplemental catalog fields are not public catalog output");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/retention/erasures"),HttpStatusCode.Forbidden,"Ordinary account cannot read payload erasure receipts");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/updates/retention/erase",new{VersionId=Guid.NewGuid(),Token=new string('A',64)}),HttpStatusCode.Forbidden,"Ordinary account cannot erase source content");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/updates/retention/assessments",new{Token=new string('A',64)}),HttpStatusCode.Forbidden,"Ordinary account cannot record retention assessments");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/updates/index",new{Token="forged"}),HttpStatusCode.Forbidden,"Ordinary account cannot bootstrap the source index");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/decision-preview"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect decision rules");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/decision-runs"),HttpStatusCode.Forbidden,"Ordinary account cannot read decision history");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/tasks"),HttpStatusCode.Forbidden,"Ordinary account cannot read quality task history");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/history"),HttpStatusCode.Forbidden,"Ordinary account cannot read primary address source evidence");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/queue"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect address discovery candidates");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/sources"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect address source registry");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/proposal-preview"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect address proposal preview");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/address-discovery/proposal-form/11111111-1111-1111-1111-111111111111"),HttpStatusCode.Forbidden,"Ordinary account cannot load address proposal form");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/quality/address-discovery/run",new{catalogIds=new[]{8,40}}),HttpStatusCode.Forbidden,"Ordinary account cannot trigger primary address discovery");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/auto-fill/preview"),HttpStatusCode.Forbidden,"Ordinary account cannot preview automatic address fill");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/quality/auto-fill/history"),HttpStatusCode.Forbidden,"Ordinary account cannot read automatic fill history");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/quality/auto-fill/apply",new{token=new string('A',64)}),HttpStatusCode.Forbidden,"Ordinary account cannot apply automatic address fill");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/quality/scan",new{after=0}),HttpStatusCode.Forbidden,"Ordinary account cannot scan quality tasks");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/quality/run",new{limit=1}),HttpStatusCode.Forbidden,"Ordinary account cannot run quality source discovery");
                await Expect(ordinaryClient.GetAsync("/api/knowledge-graph/updates/publication-preview"),HttpStatusCode.Forbidden,"Ordinary account cannot inspect controlled publication batch");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/updates/publication-batches",new{Token=new string('A',64),Note="forged"}),HttpStatusCode.Forbidden,"Ordinary account cannot apply controlled publication batch");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/updates/decision-runs",new{Token="forged"}),HttpStatusCode.Forbidden,"Ordinary account cannot record dry runs");
                await Expect(ordinaryClient.PostAsJsonAsync($"/api/knowledge-graph/updates/decision-runs/{Guid.NewGuid()}/retract",new{Note="forged"}),HttpStatusCode.Forbidden,"Ordinary account cannot retract a decision run");
                await Expect(ordinaryClient.GetAsync("/api/itineraries/10/plan-snapshots"),HttpStatusCode.Forbidden,"Public trip does not expose private snapshot history to an outsider");
                await Expect(ordinaryClient.GetAsync("/api/itineraries/10/plan-snapshots/replan-input"),HttpStatusCode.Forbidden,"Outsider cannot retrieve private replan input");
                await Expect(ordinaryClient.PostAsync("/api/knowledge-graph/ingestion/reprocess", null), HttpStatusCode.Forbidden, "Ordinary account cannot reprocess source snapshots");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/ingestion/jobs", new { limit = 30 }), HttpStatusCode.Forbidden, "Ordinary account cannot trigger collection");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/knowledge-graph/bridge", new { commit = false }), HttpStatusCode.Forbidden, "Ordinary account cannot preview or import KG");
                await Expect(ordinaryClient.PostAsJsonAsync("/api/Locations", new { Name = "Overposted location" }), HttpStatusCode.Forbidden, "Legacy location write cannot bypass catalog approval");
                await Expect(ordinaryClient.DeleteAsync("/api/Locations/1"), HttpStatusCode.Forbidden, "Legacy deletion cannot remove referenced locations");
            }
            await Expect(client.GetAsync("/api/location-catalog/entries"), HttpStatusCode.OK, "Configured editor can read catalog administration");
            await Expect(client.GetAsync("/api/admin/ai/configuration"),HttpStatusCode.OK,"Configured editor can read admin AI configuration");
            using(var status=await client.GetAsync("/api/knowledge-graph/quality/address-discovery/schedule"))
            {
                using var json=JsonDocument.Parse(await status.Content.ReadAsStringAsync());
                Assert(status.IsSuccessStatusCode&&!json.RootElement.GetProperty("options").GetProperty("enabled").GetBoolean()&&json.RootElement.GetProperty("state").ValueKind==JsonValueKind.Null,"Editor reads schedule without creating a checkpoint or enabling work");
            }
            await CheckWorkerRecoveryStatus(client, app);
            await CheckWebSocket(address, outsiderJson.RootElement.GetProperty("token").GetString()!, true);
            await TripAuthorizationHttpChecks.Run(app.Services, new Uri(address));
            await ActivityScheduleHttpChecks.Run(app.Services, client);
            await AiSaveHttpChecks.Run(app.Services, client);
            Console.WriteLine("Phase 2 HTTP/WebSocket integration checks passed.");
        }
        finally {
            await app.StopAsync();
            if (uploadRoot.StartsWith(Path.GetFullPath("tmp") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) Directory.Delete(uploadRoot, true);
        }
    }

    private static async Task CheckWorkerRecoveryStatus(HttpClient client, WebApplication app)
    {
        var path = Path.GetTempFileName();
        const string key = "KnowledgeGraph:Workers:LauncherStatusPath";
        var previous = app.Configuration[key];
        app.Configuration[key] = path;
        try
        {
            var now = DateTimeOffset.UtcNow;
            using var scope = app.Services.CreateScope();
            var kg = scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
            var heartbeat = new KgWorkerState { Key = "address-scheduler", LastHeartbeatAt = now.UtcDateTime.AddSeconds(-30), Outcome = "cycle_ok" };
            kg.WorkerStates.Add(heartbeat);
            await kg.SaveChangesAsync();
            var failure = new { code = "worker_exit", exitCode = -1, at = now.AddSeconds(-20), rawError = "private-error" };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { state = "retry_wait", updatedAt = failure.at, nextRetryAt = now.AddSeconds(40), attempt = 0, lastFailure = failure }));

            async Task<JsonElement> Monitor()
            {
                using var response = await client.GetAsync("/api/knowledge-graph/quality/address-discovery/schedule");
                response.EnsureSuccessStatusCode();
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return body.RootElement.GetProperty("monitor").Clone();
            }

            var waiting = await Monitor();
            Assert(waiting.GetProperty("status").GetString() == "retry_wait" &&
                waiting.GetProperty("nextRetryAt").GetDateTimeOffset() == now.AddSeconds(40) &&
                !waiting.GetRawText().Contains("private-error"), "Worker retry overrides old heartbeat and exposes only safe error fields");

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { state = "starting", updatedAt = now, startedAt = now, attempt = 1, lastFailure = failure }));
            heartbeat.LastHeartbeatAt = DateTime.UtcNow;
            await kg.SaveChangesAsync();
            var active = await Monitor();
            Assert(active.GetProperty("status").GetString() == "active" &&
                active.GetProperty("nextRetryAt").ValueKind == JsonValueKind.Null &&
                active.GetProperty("lastFailure").GetProperty("exitCode").GetInt32() == -1, "New heartbeat marks recovered Worker active while retaining last failure");

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { state = "exhausted", updatedAt = DateTimeOffset.UtcNow, attempt = 3, lastFailure = failure }));
            Assert((await Monitor()).GetProperty("status").GetString() == "exhausted", "Worker retry exhaustion is visible despite a recent heartbeat from the old process");
        }
        finally
        {
            app.Configuration[key] = previous;
            File.Delete(path);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine($"PASS: {message}");
    }
    private static async Task Expect(Task<HttpResponseMessage> responseTask, HttpStatusCode status, string message)
    {
        using var response = await responseTask;
        Assert(response.StatusCode == status, message + $" (received {(int)response.StatusCode})");
    }
    private static async Task CheckWebSocket(string address, string token, bool expectDenied)
    {
        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var uri = new Uri(address.Replace("http://", "ws://") + "/locationHub?access_token=" + Uri.EscapeDataString(token));
        await socket.ConnectAsync(uri, timeout.Token);
        await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e")), WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[8192];
        await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        var invocation = "{\"type\":1,\"invocationId\":\"join\",\"target\":\"JoinTripGroup\",\"arguments\":[\"10\"]}\u001e";
        await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(invocation)), WebSocketMessageType.Text, true, timeout.Token);
        while (true)
        {
            var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            foreach (var record in Encoding.UTF8.GetString(buffer, 0, received.Count).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
            {
                using var document = JsonDocument.Parse(record);
                if (!document.RootElement.TryGetProperty("type", out var type) || type.GetInt32() != 3) continue;
                Assert(document.RootElement.TryGetProperty("error", out _) == expectDenied,
                    expectDenied ? "Real WebSocket denies outsider trip join" : "Real WebSocket accepts owner with query JWT");
                socket.Abort();
                return;
            }
        }
    }
}
