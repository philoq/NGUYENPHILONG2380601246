using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;

internal static class TripAuthorizationHttpChecks
{
    public static async Task Run(IServiceProvider services, Uri address)
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            for (var id = 101; id <= 106; id++)
                db.Users.Add(new User { UserId = id, Username = "audit-" + id, Email = $"audit-{id}@example.invalid", PasswordHash = "unused" });
            db.Itineraries.AddRange(
                new Itinerary { ItineraryId = 900, OwnerId = 101, Title = "Private", TotalFund = 100, IsPublic = false,
                    StartDate = new DateOnly(2026, 12, 1), Budget = 500, PackingListJson = "[]", AiPlanningInputJson = "{}" },
                new Itinerary { ItineraryId = 901, OwnerId = 101, Title = "Public", TotalFund = 200, IsPublic = true,
                    Budget = 999, PackingListJson = "private-packing-data" },
                new Itinerary { ItineraryId = 902, OwnerId = 9999, Title = "Unrelated private", TotalFund = 300, IsPublic = false });
            foreach (var trip in new[] { 900, 901 })
            {
                db.ItineraryMembers.AddRange(
                    new ItineraryMember { ItineraryId = trip, UserId = 101, Role = "Owner", Status = "Accepted" },
                    new ItineraryMember { ItineraryId = trip, UserId = 102, Role = "Member", Status = "Accepted" },
                    new ItineraryMember { ItineraryId = trip, UserId = 103, Role = "Member", Status = "Pending" },
                    new ItineraryMember { ItineraryId = trip, UserId = 104, Role = "Member", Status = "Rejected" },
                    new ItineraryMember { ItineraryId = trip, UserId = 106, Role = "Deputy", Status = "Accepted" });
            }
            foreach (var trip in new[] { 900, 901, 902 })
            {
                db.ItineraryDays.Add(new ItineraryDay { DayId = trip, ItineraryId = trip, DayNumber = 1 });
                db.Locations.Add(new Location { LocationId = trip, Name = "Location " + trip });
                db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = trip, DayId = trip, LocationId = trip, VisitOrder = 1 });
                db.Expenses.Add(new Expense { ExpenseId = trip, ItineraryId = trip, PaidByUserId = 101, Amount = trip, Description = "Private cost", Category = "food" });
            }
            await db.SaveChangesAsync();
        }

        var key = services.GetRequiredService<IConfiguration>()["Jwt:Key"]!;
        var privatePaths = new[] { "ItineraryDays/900", "ItineraryDays/by-itinerary/900", "ItineraryDestinations/900",
            "ItineraryDestinations/by-day/900", "Expenses/900", "Expenses/Itinerary/900/splits/summary", "Itineraries/900", "Itineraries/full/900",
            "ItineraryMembers/900", "ItineraryMembers/by-itinerary/900" };
        using (var anonymous = new HttpClient { BaseAddress = address })
        {
            foreach (var path in privatePaths.Concat(new[] { "ItineraryDays", "ItineraryDestinations", "Expenses", "ItineraryMembers" }))
                await Expect(anonymous.GetAsync("/api/" + path), HttpStatusCode.Unauthorized, "anonymous " + path);
            await Expect(anonymous.PutAsJsonAsync("/api/Itineraries/900/add-fund", new { Amount = 1 }), HttpStatusCode.Unauthorized, "anonymous fund");
            await Expect(anonymous.PutAsJsonAsync("/api/Itineraries/900", new { Title = "forged" }), HttpStatusCode.Unauthorized, "anonymous rename");
            await Expect(anonymous.PostAsJsonAsync("/api/Itineraries/900/clone", new { Title = "forged" }), HttpStatusCode.Unauthorized, "anonymous clone");
        }

        for (var userId = 101; userId <= 106; userId++)
        {
            using var client = Client(address, key, userId);
            var participant = userId is 101 or 102 or 106;
            foreach (var path in privatePaths)
            {
                using var response = await client.GetAsync("/api/" + path);
                Check(participant ? response.IsSuccessStatusCode : response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
                    $"user {userId}: private {path} -> {(int)response.StatusCode}");
            }
            foreach (var (path, field) in new[] { ("ItineraryDays", "itineraryId"), ("ItineraryDestinations", "dayId"), ("Expenses", "itineraryId"), ("ItineraryMembers", "itineraryId") })
            {
                using var response = await client.GetAsync("/api/" + path);
                Check(response.IsSuccessStatusCode, $"user {userId}: filtered {path} list");
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var ids = json.RootElement.EnumerateArray().Select(e => e.GetProperty(field).GetInt32()).ToArray();
                Check(!ids.Contains(902) && ids.Contains(900) == participant &&
                    (path is not ("Expenses" or "ItineraryMembers") || ids.Contains(901) == participant),
                    $"user {userId}: {path} contains only authorized private/financial rows");
            }
            foreach (var path in new[] { "ItineraryDays/901", "ItineraryDays/by-itinerary/901", "ItineraryDestinations/901", "ItineraryDestinations/by-day/901" })
                await Expect(client.GetAsync("/api/" + path), HttpStatusCode.OK, $"user {userId}: public schedule {path}");
            foreach (var path in new[] { "Expenses/901", "Expenses/Itinerary/901/splits/summary", "ItineraryMembers/by-itinerary/901" })
            {
                using var response = await client.GetAsync("/api/" + path);
                Check(participant ? response.IsSuccessStatusCode : response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
                    $"user {userId}: public visibility does not grant financial access");
            }
            if (!participant)
            {
                using var full = await client.GetAsync("/api/Itineraries/full/901");
                using var json = JsonDocument.Parse(await full.Content.ReadAsStringAsync());
                Check(full.IsSuccessStatusCode && json.RootElement.GetProperty("totalFund").ValueKind == JsonValueKind.Null &&
                    json.RootElement.GetProperty("expenses").GetArrayLength() == 0 && json.RootElement.GetProperty("itineraryMembers").GetArrayLength() == 0,
                    $"user {userId}: public full snapshot redacts fund, actual expenses and membership");
                using var simple = await client.GetAsync("/api/Itineraries/901");
                using var simpleJson = JsonDocument.Parse(await simple.Content.ReadAsStringAsync());
                Check(simple.IsSuccessStatusCode && simpleJson.RootElement.GetProperty("totalFund").ValueKind == JsonValueKind.Null,
                    $"user {userId}: basic public snapshot does not expose fund");
            }
            foreach (var tripId in new[] { 900, 901 })
                await Expect(client.PutAsJsonAsync($"/api/Itineraries/{tripId}/add-fund", new { Amount = 1 }),
                    participant ? HttpStatusCode.OK : HttpStatusCode.Forbidden, $"user {userId}: fund permission on {tripId}");
            if (userId != 101)
                await Expect(client.PutAsJsonAsync("/api/Itineraries/900", new { Title = "Unauthorized rename" }), HttpStatusCode.Forbidden,
                    $"user {userId}: rename remains owner-only");
            if (!participant)
            {
                await Expect(client.PostAsJsonAsync("/api/Expenses", new { ItineraryId = 900, Description = "forged", Amount = 1, ExpenseDate = "2026-12-01" }),
                    HttpStatusCode.Forbidden, $"user {userId}: pending/rejected/outsider cannot add expense");
                await Expect(client.PostAsJsonAsync("/api/Itineraries/900/clone", new { Title = "Forbidden copy", IncludeExpenses = false }),
                    HttpStatusCode.Forbidden, $"user {userId}: cloning cannot bypass private schedule authorization");
                await Expect(client.PostAsJsonAsync("/api/Itineraries/901/clone", new { Title = "Forbidden financial copy", IncludeExpenses = true }),
                    HttpStatusCode.Forbidden, $"user {userId}: cloning public schedule cannot expose actual expenses");
            }
        }

        using var owner = Client(address, key, 101);
        using (var outsider = Client(address, key, 105))
        {
            using var clone = await outsider.PostAsJsonAsync("/api/Itineraries/901/clone", new { Title = "Public schedule copy", IncludeExpenses = false });
            Check(clone.IsSuccessStatusCode, "public schedule remains clonable without financial data");
            using var json = JsonDocument.Parse(await clone.Content.ReadAsStringAsync());
            var id = json.RootElement.GetProperty("newItineraryId").GetInt32();
            var copy = await Trip(services, id);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            Check(copy.OwnerId == 105 && copy.TotalFund == 0 && copy.Budget == null && copy.PackingListJson == null &&
                !await db.Expenses.AnyAsync(e => e.ItineraryId == id), "public copy excludes private financial and packing data");
        }
        var before = await Trip(services, 900);
        using (var clone = await owner.PostAsJsonAsync("/api/Itineraries/900/clone", new { Title = "Owner financial copy", IncludeExpenses = true }))
        {
            Check(clone.IsSuccessStatusCode, "participant can explicitly copy authorized actual expenses");
            using var json = JsonDocument.Parse(await clone.Content.ReadAsStringAsync());
            var id = json.RootElement.GetProperty("newItineraryId").GetInt32();
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            Check((await Trip(services, id)).TotalFund == before.TotalFund && await db.Expenses.AnyAsync(e => e.ItineraryId == id),
                "authorized financial copy retains fund and expenses");
        }
        Check(before.TotalFund == 103, "only owner, accepted member and deputy changed the private fund");
        foreach (var amount in new[] { -1m, 0m, 0.001m, 1.001m, AddFundRequest.MaximumAmount + 1 })
            await Expect(owner.PutAsJsonAsync("/api/Itineraries/900/add-fund", new { Amount = amount }), HttpStatusCode.BadRequest, "invalid amount " + amount);
        Check((await Trip(services, 900)).TotalFund == before.TotalFund, "invalid additions do not change the balance");
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/900/add-fund", new { Amount = 0.01m }), HttpStatusCode.OK, "smallest currency precision accepted");
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/900", new {
            ItineraryId = 900, Title = " Renamed ", OwnerId = 105, TotalFund = 999, IsPublic = true, IsTemplate = true,
            StartDate = "2030-01-01", Budget = 999, AiPlanningInputJson = "forged", PackingListJson = "forged"
        }), HttpStatusCode.NoContent, "legacy full payload ignores protected fields");
        var after = await Trip(services, 900);
        Check(after.Title == "Renamed" && after.OwnerId == 101 && after.TotalFund == before.TotalFund + 0.01m && after.IsPublic == false &&
            !after.IsTemplate && after.StartDate == before.StartDate && after.Budget == before.Budget && after.AiPlanningInputJson == "{}" && after.PackingListJson == "[]",
            "rename changes only the title, preserving all protected metadata");
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/900", new { Title = "Title only" }), HttpStatusCode.NoContent, "title-only update supported");
        foreach (var body in new[] { new { Title = "" }, new { Title = "   " }, new { Title = new string('x', 256) } })
            await Expect(owner.PutAsJsonAsync("/api/Itineraries/900", body), HttpStatusCode.BadRequest, "invalid title rejected");
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/900", new { ItineraryId = 901, Title = "Wrong ID" }), HttpStatusCode.BadRequest, "mismatched legacy ID rejected");
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/900/add-fund", new { Amount = AddFundRequest.MaximumAmount }), HttpStatusCode.OK,
            "documented per-request maximum accepted");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            (await db.Itineraries.FindAsync(901))!.TotalFund = 9_999_999_999_999_999.98m;
            await db.SaveChangesAsync();
        }
        await Expect(owner.PutAsJsonAsync("/api/Itineraries/901/add-fund", new { Amount = 0.02m }), HttpStatusCode.BadRequest,
            "addition cannot overflow SQL decimal(18,2)");
        Check((await Trip(services, 901)).TotalFund == 9_999_999_999_999_999.98m, "overflow attempt leaves balance unchanged");
        await Expect(owner.PutAsJsonAsync("/api/Expenses/900", new { ExpenseId = 900, ItineraryId = 902, PaidByUserId = 105,
            Description = "Safe edit", Amount = 900, Category = "food", Date = "2026-12-01"
        }), HttpStatusCode.NoContent, "expense edit cannot move a row to another trip");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var expense = await db.Expenses.SingleAsync(e => e.ExpenseId == 900);
            Check(expense.ItineraryId == 900 && expense.PaidByUserId == 101 && expense.Description == "Safe edit" &&
                !await db.ExpenseSplits.AnyAsync(s => s.SplitId == 999), "expense edit preserves trip, payer and server split relationships");
            var member = await db.ItineraryMembers.SingleAsync(m => m.ItineraryId == 900 && m.UserId == 102);
            db.Expenses.Add(new Expense { ExpenseId = 904, ItineraryId = 900, PaidByUserId = 102, Amount = 10, Category = "food" });
            member.Status = "Rejected";
            await db.SaveChangesAsync();
        }
        using (var revoked = Client(address, key, 102))
        {
            await Expect(revoked.GetAsync("/api/ItineraryDestinations/900"), HttpStatusCode.NotFound, "membership revocation takes effect on next read");
            await Expect(revoked.PutAsJsonAsync("/api/Itineraries/900/add-fund", new { Amount = 1 }), HttpStatusCode.Forbidden, "revoked member cannot fund");
            await Expect(revoked.PutAsJsonAsync("/api/Expenses/904", new { ExpenseId = 904, ItineraryId = 900, Description = "forged", Amount = 1,
                Category = "food", Date = "2026-12-01" }), HttpStatusCode.Forbidden, "former payer cannot edit private expense after removal");
            await Expect(revoked.DeleteAsync("/api/Expenses/904"), HttpStatusCode.Forbidden, "former payer cannot delete private expense after removal");
        }

        using var created = await owner.PostAsJsonAsync("/api/Itineraries", new {
            Title = "New safe trip", OwnerId = 105, TotalFund = 999, IsPublic = true,
            ItineraryMembers = new[] { new { UserId = 105, Status = "Accepted", Role = "Owner" } }
        });
        Check(created.StatusCode == HttpStatusCode.Created, "title-only create remains compatible");
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var newId = createdJson.RootElement.GetProperty("itineraryId").GetInt32();
        var newTrip = await Trip(services, newId);
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var members = await db.ItineraryMembers.Where(m => m.ItineraryId == newId).ToListAsync();
            Check(newTrip.OwnerId == 101 && newTrip.TotalFund == 0 && newTrip.IsPublic == false && members.Count == 1 &&
                members[0].UserId == 101 && members[0].Status == "Accepted", "creation cannot inject owner, balance, publicity or members");
        }
        await CheckConcurrentFund(services);
        Console.WriteLine("Trip authorization HTTP checks passed (owner, accepted member/deputy, pending, rejected, outsider and anonymous).");
    }

    private static async Task CheckConcurrentFund(IServiceProvider services)
    {
        using var scopeA = services.CreateScope();
        using var scopeB = services.CreateScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
        var original = (await dbA.Itineraries.FindAsync(900))!.TotalFund;
        await dbB.Itineraries.FindAsync(900); // Both contexts deliberately hold the same original balance.
        var identity = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "101") }, "test"))
        } };
        var a = ActivatorUtilities.CreateInstance<ItinerariesController>(scopeA.ServiceProvider);
        var b = ActivatorUtilities.CreateInstance<ItinerariesController>(scopeB.ServiceProvider);
        a.ControllerContext = identity; b.ControllerContext = identity;
        await a.AddFund(900, new AddFundRequest { Amount = 2 });
        var conflicted = false;
        try { await b.AddFund(900, new AddFundRequest { Amount = 3 }); }
        catch (DbUpdateConcurrencyException) { conflicted = true; }
        Check(conflicted && (await Trip(services, 900)).TotalFund == original + 2, "stale concurrent addition cannot overwrite a successful addition");
        using var retryScope = services.CreateScope();
        var retry = ActivatorUtilities.CreateInstance<ItinerariesController>(retryScope.ServiceProvider);
        retry.ControllerContext = identity;
        await retry.AddFund(900, new AddFundRequest { Amount = 3 });
        Check((await Trip(services, 900)).TotalFund == original + 5, "fresh retry preserves both additions");
    }

    private static HttpClient Client(Uri address, string key, int id)
    {
        var token = new JwtSecurityToken(claims: new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        var client = new HttpClient { BaseAddress = address };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }
    private static async Task<Itinerary> Trip(IServiceProvider services, int id)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>().Itineraries.AsNoTracking().SingleAsync(i => i.ItineraryId == id);
    }
    private static async Task Expect(Task<HttpResponseMessage> task, HttpStatusCode expected, string message)
    {
        using var response = await task;
        Check(response.StatusCode == expected, $"{message}: {(int)response.StatusCode}");
    }
    private static void Check(bool passed, string message)
    {
        if (!passed) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}
