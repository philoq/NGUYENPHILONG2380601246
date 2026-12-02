using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Helpers;
using TravelPlannerAPI.Hubs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class Phase2Checks
{
    private static int _checks;
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
        Console.WriteLine($"PASS: {message}");
    }
    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception
    {
        try { await action(); }
        catch (T) { Check(true, message); return; }
        throw new Exception(message);
    }

    internal static async Task RunAsync()
    {
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gemini:ApiKey"] = "unused-test-key"
        }).Build();
        var userService = new UserService(db, config, null!);
        const string password = "TestPassword123!";
        var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password))).ToLowerInvariant();
        db.Users.AddRange(Enumerable.Range(1, 4).Select(id => new User
        {
            UserId = id, Username = $"user{id}", Email = $"user{id}@example.com", PasswordHash = legacy
        }));
        db.Itineraries.Add(new Itinerary { ItineraryId = 10, OwnerId = 1, Title = "Public trip", IsPublic = true });
        db.ItineraryMembers.AddRange(
            new ItineraryMember { ItineraryId = 10, UserId = 2, Status = "Accepted", Role = "Member" },
            new ItineraryMember { ItineraryId = 10, UserId = 3, Status = "Pending", Role = "Member" });
        await db.SaveChangesAsync();

        await Reject<UnauthorizedAccessException>(() => userService.LoginAsync(new LoginRequest
            { Username = "user1", PasswordHash = "wrong-password" }), "Wrong legacy password is rejected");
        Check((await db.Users.FindAsync(1))!.PasswordHash == legacy, "Failed login does not upgrade a hash");
        await userService.LoginAsync(new LoginRequest { Username = "user1", PasswordHash = password });
        var upgraded = (await db.Users.FindAsync(1))!.PasswordHash;
        Check(!SecurityHelper.IsLegacyHash(upgraded) && SecurityHelper.VerifyPassword(password, upgraded), "Legacy login upgrades to verified BCrypt");
        await userService.LoginAsync(new LoginRequest { Username = "user1", PasswordHash = password });
        Check((await db.Users.FindAsync(1))!.PasswordHash == upgraded, "Repeated BCrypt login preserves its hash");
        var saltHash = SecurityHelper.HashPassword(password);
        Check(saltHash != upgraded, "BCrypt uses a random salt");
        var longPassword = new string('a', 80) + "tail-one";
        var longHash = SecurityHelper.HashPassword(longPassword);
        Check(SecurityHelper.VerifyPassword(longPassword, longHash) &&
            !SecurityHelper.VerifyPassword(new string('a', 80) + "tail-two", longHash), "Long passwords retain significant characters beyond 72 bytes");
        Check(!SecurityHelper.VerifyPassword(password, "malformed"), "Malformed password hash fails verification");
        await userService.RegisterAsync(new RegisterUserRequest { Username = "newuser", Email = "new@example.com", PasswordHash = password });
        var newUser = await db.Users.SingleAsync(u => u.Username == "newuser");
        Check(!SecurityHelper.IsLegacyHash(newUser.PasswordHash) && SecurityHelper.VerifyPassword(password, newUser.PasswordHash), "Registration stores BCrypt");
        await Reject<ArgumentException>(() => userService.ChangePasswordAsync(1,
            new ChangePasswordRequest { OldPassword = "wrong", NewPassword = "NewPassword123!" }), "Password change rejects wrong old password");
        await userService.ChangePasswordAsync(1, new ChangePasswordRequest { OldPassword = password, NewPassword = "NewPassword123!" });
        Check(!SecurityHelper.VerifyPassword(password, (await db.Users.FindAsync(1))!.PasswordHash), "Password change invalidates the old password");
        await userService.ChangePasswordAsync(2, new ChangePasswordRequest { OldPassword = password, NewPassword = "NewPassword123!" });
        Check(!SecurityHelper.IsLegacyHash((await db.Users.FindAsync(2))!.PasswordHash), "Legacy password change also upgrades to BCrypt");

        var publicJson = JsonSerializer.Serialize(await userService.GetUsersAsync());
        Check(!publicJson.Contains("PasswordHash") && !publicJson.Contains("Email"), "User list exposes only public DTO fields");
        Check(!JsonSerializer.Serialize(newUser).Contains("PasswordHash"), "Entity serialization also hides password hashes");
        Check(await userService.GetUserAsync(1) != null, "Get user returns a public DTO");
        await Reject<UnauthorizedAccessException>(() => userService.PutUserAsync(2, new UpdateProfileRequest { FullName = "Hacked" }, 1), "Cannot update another account");
        await Reject<UnauthorizedAccessException>(() => userService.DeleteUserAsync(2, 1), "Cannot delete another account");
        await userService.PutUserAsync(1, new UpdateProfileRequest { FullName = "Owner" }, 1);
        Check((await db.Users.FindAsync(1))!.FullName == "Owner", "Own profile update succeeds");
        Check(typeof(UsersController).IsDefined(typeof(AuthorizeAttribute), true), "Account controller requires authentication");
        Check(typeof(UsersController).GetMethod("Register")!.IsDefined(typeof(AllowAnonymousAttribute), true), "Registration remains anonymous");
        Check(typeof(UsersController).GetMethod("Login")!.IsDefined(typeof(AllowAnonymousAttribute), true), "Login remains anonymous");

        using var http = new HttpClient();
        var gemini = new GeminiService(http, config);
        var ai = new AiItineraryService(db, gemini);
        var aiController = new AiItineraryController(ai) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var save = new AiSaveRequest { OwnerId = 999, GeneratedData = new AiItineraryResponse
        {
            Title = "AI trip", Days = new() { new AiItineraryDay { DayNumber = 1, Destinations = new()
            { new AiItineraryDestination { LocationName = "Museum", ExpectedArrivalTime = "09:00", Latitude = 10, Longitude = 106 } } } }
        } };
        Check(await aiController.SaveGeneratedItinerary(save) is UnauthorizedResult, "AI save requires JWT identity");
        aiController.HttpContext.User = Principal(1);
        Check(await aiController.SaveGeneratedItinerary(save) is OkObjectResult, "Authenticated AI save succeeds");
        var saved = await db.Itineraries.SingleAsync(i => i.Title == "AI trip");
        Check(saved.OwnerId == 1, "AI save ignores forged OwnerId");
        Check(await db.ItineraryMembers.AnyAsync(m => m.ItineraryId == saved.ItineraryId && m.UserId == 1 && m.Role == "Owner" && m.Status == "Accepted"), "AI save creates accepted owner membership");
        save.GeneratedData.Days[0].DayNumber = 2;
        await Reject<ArgumentException>(() => ai.SaveGeneratedItineraryAsync(save, 1), "AI save rejects nonconsecutive days");
        save.GeneratedData.Days[0].DayNumber = 1;
        save.GeneratedData.Days[0].Destinations[0].ExpectedArrivalTime = "25:00";
        await Reject<ArgumentException>(() => ai.SaveGeneratedItineraryAsync(save, 1), "AI save rejects invalid arrival time");
        save.GeneratedData.Days[0].Destinations[0].ExpectedArrivalTime = "09:00";
        save.GeneratedData.Days[0].Destinations[0].Latitude = 91;
        await Reject<ArgumentException>(() => ai.SaveGeneratedItineraryAsync(save, 1), "AI save rejects invalid coordinates");

        var tripService = new ItineraryService(db, config, gemini, new WeatherService(http));
        await Reject<UnauthorizedAccessException>(() => tripService.SendMessageAsync(10, new ChatRequest { Message = "Intrusion" }, 4), "Public trip does not allow outsider REST chat");
        await tripService.SendMessageAsync(10, new ChatRequest { Message = "Hello" }, 2);
        Check(await db.ChatMessages.AnyAsync(m => m.UserId == 2 && m.Message == "Hello"), "Accepted member can send REST chat");

        var groups = new TestGroups();
        var registry = new TripConnectionRegistry(new TestHubContext<ItineraryHub>(groups), new TestHubContext<LocationHub>(groups));
        var clients = new TestClients();
        var locationHub = new LocationHub(db, registry) { Context = new TestContext(4), Groups = groups, Clients = clients };
        await Reject<HubException>(() => locationHub.JoinTripGroup("10"), "Public trip does not grant outsider live location access");
        locationHub.Context = new TestContext(3);
        await Reject<HubException>(() => locationHub.JoinTripGroup("10"), "Pending invite cannot join live location group");
        locationHub.Context = new TestContext(2);
        await locationHub.JoinTripGroup("010");
        Check(groups.Active.Contains(("connection-2", "10")), "Hub normalizes trip group IDs");
        await locationHub.UpdateLocation("10", "999", "Impersonated", 10, 106);
        Check((string)clients.Proxy.Arguments[0]! == "2" && (string)clients.Proxy.Arguments[1]! == "user2", "Location identity comes from authenticated account");
        await Reject<HubException>(() => locationHub.UpdateLocation("10", "2", "user2", double.NaN, 106), "Hub rejects nonfinite coordinates");
        var itineraryHub = new ItineraryHub(db, registry) { Context = new TestContext(2), Groups = groups, Clients = clients };
        await itineraryHub.JoinItinerary("10");
        await itineraryHub.SendMessage("10", "999", "Impersonated", "Message", "forged-time");
        var message = JsonSerializer.Serialize(clients.Proxy.Arguments[0]);
        Check(message.Contains("\"userId\":2") && !message.Contains("Impersonated") && !message.Contains("forged-time"), "Chat hub ignores forged identity and timestamp");
        await Reject<HubException>(() => itineraryHub.NotifyItineraryUpdate("10", "edit", "fake"), "Regular members cannot broadcast leader updates");
        var membership = await db.ItineraryMembers.FindAsync(10, 2);
        db.ItineraryMembers.Remove(membership!);
        await db.SaveChangesAsync();
        await registry.RevokeAsync(10, 2);
        Check(!groups.Active.Contains(("connection-2", "10")), "Membership revocation removes live subscriptions");
        await Reject<HubException>(() => itineraryHub.SendVote("10", "1", "2", "user2"), "Revoked member cannot invoke hub actions");
        Check(new[] { typeof(ItineraryHub), typeof(LocationHub), typeof(PostHub), typeof(NotificationHub) }
            .All(t => t.IsDefined(typeof(AuthorizeAttribute), true)), "All hubs require authentication");

        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureJwt(config);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        foreach (var path in new[] { "/itineraryHub", "/locationHub", "/notificationHub", "/postHub", "/api/Users", "/itineraryHub-other" })
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            context.Request.QueryString = new QueryString("?access_token=test-token");
            var eventContext = new MessageReceivedContext(context,
                new AuthenticationScheme("Bearer", null, typeof(JwtBearerHandler)), options);
            await options.Events.OnMessageReceived(eventContext);
            Check(eventContext.Token == (path.EndsWith("Hub") ? "test-token" : null), $"Query token scope: {path}");
        }
        Console.WriteLine($"Phase 2 passed: {_checks} checks.");
    }

    private static ClaimsPrincipal Principal(int userId) => new(new ClaimsIdentity(
        new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Name, "untrusted-old-name") }, "test"));

    private sealed class TestContext(int userId) : HubCallerContext
    {
        public override string ConnectionId => $"connection-{userId}";
        public override string UserIdentifier => userId.ToString();
        public override ClaimsPrincipal User => Principal(userId);
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
    private sealed class TestGroups : IGroupManager
    {
        public HashSet<(string, string)> Active { get; } = new();
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        { Active.Add((connectionId, groupName)); return Task.CompletedTask; }
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        { Active.Remove((connectionId, groupName)); return Task.CompletedTask; }
    }
    private sealed class TestProxy : IClientProxy
    {
        public object?[] Arguments { get; private set; } = Array.Empty<object?>();
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        { Arguments = args; return Task.CompletedTask; }
    }
    private sealed class TestClients : IHubCallerClients, IHubClients
    {
        public TestProxy Proxy { get; } = new();
        public IClientProxy All => Proxy;
        public IClientProxy Caller => Proxy;
        public IClientProxy Others => Proxy;
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => Proxy;
        public IClientProxy Client(string id) => Proxy;
        public IClientProxy Clients(IReadOnlyList<string> ids) => Proxy;
        public IClientProxy Group(string name) => Proxy;
        public IClientProxy GroupExcept(string name, IReadOnlyList<string> ids) => Proxy;
        public IClientProxy Groups(IReadOnlyList<string> names) => Proxy;
        public IClientProxy OthersInGroup(string name) => Proxy;
        public IClientProxy User(string id) => Proxy;
        public IClientProxy Users(IReadOnlyList<string> ids) => Proxy;
    }
    private sealed class TestHubContext<T>(TestGroups groups) : IHubContext<T> where T : Hub
    {
        public IHubClients Clients { get; } = new TestClients();
        public IGroupManager Groups => groups;
    }
}
