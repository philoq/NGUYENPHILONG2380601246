using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.Models;

internal static class AiSaveHttpChecks
{
    public sealed class TestClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }
    public static async Task Run(IServiceProvider services, HttpClient owner)
    {
        const string path = "/api/AiItinerary/save";
        object Payload(Guid id, string title = "Retry-safe plan", string date = "2026-12-01") => new {
            SaveRequestId = id, OwnerId = 999, StartDate = date, GeneratedData = new { Title = title,
                Days = new[] { new { DayNumber = 1, Destinations = new[] { new {
                    LocationName = "Retry test location", Address = "", ExpectedArrivalTime = "09:00", Notes = "Preserved notes", DurationMinutes = 60
                } } } } }
        };
        var id = Guid.NewGuid();
        var payload = Payload(id);
        // Treat the initial successful response as lost; the user resends the same saved draft.
        var first = await Saved(owner.PostAsJsonAsync(path, payload));
        var second = await Saved(owner.PostAsJsonAsync(path, payload));
        Check(first == second, "lost-response retry returns the committed trip instead of creating a duplicate");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            Check(await db.AiSaveOperations.CountAsync(o => o.UserId == 1 && o.RequestId == id) == 1 &&
                await db.PlanSnapshots.CountAsync(s => s.ItineraryId == first) == 1,
                "retry keeps one durable operation and one save snapshot");
            Check((await db.Itineraries.FindAsync(first))!.OwnerId == 1, "idempotency owner comes from JWT, not posted OwnerId");
        }
        await Expect(owner.PostAsJsonAsync(path, Payload(id, "Changed body")), HttpStatusCode.Conflict, "same key with a different plan is rejected");
        await Expect(owner.PostAsJsonAsync(path, Payload(id, date: "2026-12-02")), HttpStatusCode.Conflict, "same key with a changed start date is rejected");
        var parallelKey = Guid.NewGuid();
        var parallel = await Task.WhenAll(Saved(owner.PostAsJsonAsync(path, Payload(parallelKey))), Saved(owner.PostAsJsonAsync(path, Payload(parallelKey))));
        Check(parallel[0] == parallel[1], "simultaneous requests with the same operation create one trip");
        var intentional = await Saved(owner.PostAsJsonAsync(path, Payload(Guid.NewGuid())));
        Check(intentional != first, "a new operation intentionally creates a separate trip");

        using var other = new HttpClient { BaseAddress = owner.BaseAddress };
        using var login = await other.PostAsJsonAsync("/api/Users/login", new { Username = "outsider", PasswordHash = "TestPassword123!" });
        using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginJson.RootElement.GetProperty("token").GetString());
        var otherTrip = await Saved(other.PostAsJsonAsync(path, payload));
        Check(otherTrip != first, "same UUID is isolated between authenticated accounts");

        await Expect(owner.PostAsJsonAsync(path, Payload(Guid.Empty)), HttpStatusCode.BadRequest, "empty operation ID is rejected");
        var failedKey = Guid.NewGuid();
        await Expect(owner.PostAsJsonAsync(path, new { SaveRequestId = failedKey, GeneratedData = new { Title = "invalid", Days = Array.Empty<object>() } }),
            HttpStatusCode.BadRequest, "failed validation does not commit an operation");
        using (var scope = services.CreateScope())
            Check(!await scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>().AiSaveOperations.AnyAsync(o => o.RequestId == failedKey),
                "invalid request leaves no pending operation");
        await Saved(owner.PostAsJsonAsync(path, Payload(failedKey)));

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            // Load the dependent to exercise EF SetNull; SQL Server also enforces this FK action.
            await db.AiSaveOperations.SingleAsync(o => o.UserId == 1 && o.RequestId == id);
            db.Itineraries.Remove((await db.Itineraries.FindAsync(first))!);
            await db.SaveChangesAsync();
        }
        await Expect(owner.PostAsJsonAsync(path, payload), HttpStatusCode.Gone, "late retry after trip deletion cannot recreate it");
        using (var generated = await owner.PostAsJsonAsync("/api/AiItinerary/generate", new {
            Destination = "Đà Lạt", NumberOfDays = 1, NumberOfPeople = 2, StartDate = "2026-12-01"
        }))
        {
            Check(generated.IsSuccessStatusCode, "create receipt fixture without model/network calls");
            using var plan = JsonDocument.Parse(await generated.Content.ReadAsStringAsync());
            var receiptKey = Guid.NewGuid();
            var receiptBody = new { SaveRequestId = receiptKey, StartDate = "2026-12-01", GeneratedData = plan.RootElement.Clone() };
            var stored = await Saved(owner.PostAsJsonAsync(path, receiptBody));
            ((TestClock)services.GetRequiredService<TimeProvider>()).Offset = TimeSpan.FromHours(25);
            Check(await Saved(owner.PostAsJsonAsync(path, receiptBody)) == stored,
                "retry of a committed save works even after its generation receipt expires");
            await Expect(owner.PostAsJsonAsync(path, new { SaveRequestId = Guid.NewGuid(), receiptBody.StartDate, receiptBody.GeneratedData }),
                HttpStatusCode.BadRequest, "a new save cannot use an expired generation receipt");
        }
        Console.WriteLine("AI save idempotency HTTP checks passed.");
    }
    private static async Task<int> Saved(Task<HttpResponseMessage> task)
    {
        using var response = await task;
        var text = await response.Content.ReadAsStringAsync();
        Check(response.StatusCode == HttpStatusCode.OK, $"AI save accepted: {(int)response.StatusCode}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("itineraryId").GetInt32();
    }
    private static async Task Expect(Task<HttpResponseMessage> task, HttpStatusCode status, string message)
    {
        using var response = await task;
        Check(response.StatusCode == status, $"{message}: {(int)response.StatusCode}");
    }
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}
