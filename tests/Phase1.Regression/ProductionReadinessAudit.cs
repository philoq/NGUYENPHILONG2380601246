using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Calls real controller actions with an authenticated outsider and an isolated database.
// No SQL connection, source fetch, production mutation or credentials are required.
internal static class ProductionReadinessAudit
{
    public static async Task Run()
    {
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase("readiness-" + Guid.NewGuid()).Options);
        var trip = new Itinerary { ItineraryId = 10, OwnerId = 1, Title = "Private audit trip", IsPublic = false, TotalFund = 100 };
        db.Itineraries.Add(trip);
        db.ItineraryDays.Add(new ItineraryDay { DayId = 20, ItineraryId = 10, DayNumber = 1 });
        db.Locations.Add(new Location { LocationId = 30, Name = "Audit location" });
        db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = 40, DayId = 20, LocationId = 30, VisitOrder = 1 });
        db.Expenses.Add(new Expense { ExpenseId = 50, ItineraryId = 10, PaidByUserId = 1, Amount = 100, Category = "food" });
        await db.SaveChangesAsync();

        var checks = new List<(string Id, bool Passed, string Evidence)>();
        var outsider = new ControllerContext { HttpContext = new DefaultHttpContext {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2") }, "audit"))
        } };
        // These two actions use only the DbContext, not the injected itinerary service.
        var trips = new ItinerariesController(db, null!) { ControllerContext = outsider };
        var fundResult = await trips.AddFund(10, new AddFundRequest { Amount = 25 });
        checks.Add(("SEC-01", fundResult is ForbidResult || fundResult is ObjectResult { StatusCode: 403 },
            $"Authenticated nonmember AddFund returned {Status(fundResult)}; stored fund={trip.TotalFund}."));

        trips.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1") }, "audit"))
        } };
        var negative = await trips.AddFund(10, new AddFundRequest { Amount = -200 });
        checks.Add(("SEC-02", negative is BadRequestResult || negative is ObjectResult { StatusCode: 400 },
            $"Owner AddFund(-200) returned {Status(negative)}; stored fund={trip.TotalFund}."));

        var destinations = new ItineraryDestinationsController(new ItineraryDestinationService(db)) { ControllerContext = outsider };
        var points = await destinations.GetItineraryDestination(40);
        checks.Add(("SEC-03", points.Result is ForbidResult || points.Result is NotFoundResult,
            $"Nonmember reads private destination: {Status(points.Result)}."));
        var days = new ItineraryDaysController(new ItineraryDayService(db), null!) { ControllerContext = outsider };
        var day = await days.GetItineraryDay(20);
        checks.Add(("SEC-04", day.Result is ForbidResult || day.Result is NotFoundResult,
            $"Nonmember reads private day: {Status(day.Result)}."));
        var expenses = new ExpensesController(new ExpenseService(db), null!) { ControllerContext = outsider };
        var expense = await expenses.GetExpense(50);
        checks.Add(("SEC-05", expense.Result is ForbidResult || expense.Result is NotFoundResult,
            $"Nonmember reads private expense: {Status(expense.Result)}."));

        var forgedUpdate = System.Text.Json.JsonSerializer.Deserialize<RenameItineraryRequest>(
            "{\"ItineraryId\":10,\"OwnerId\":2,\"Title\":\"Rename\",\"TotalFund\":999}")!;
        var update = await trips.PutItinerary(10, forgedUpdate);
        checks.Add(("SEC-06", trip.OwnerId == 1 && trip.TotalFund != 999,
            $"Owner metadata update returned {Status(update)}; owner={trip.OwnerId}, fund={trip.TotalFund}."));
        foreach (var check in checks)
            Console.WriteLine($"{(check.Passed ? "PASS" : "FAIL")} {check.Id}: {check.Evidence}");
        Console.WriteLine($"Isolated controller audit: {checks.Count(c => c.Passed)}/{checks.Count} security expectations met. Not an HTTP/middleware or SQL test.");
        Environment.ExitCode = checks.Any(c => !c.Passed) ? 1 : 0;
    }

    private static string Status(IActionResult? result) => result switch {
        ObjectResult r => (r.StatusCode ?? 200).ToString(),
        StatusCodeResult r => r.StatusCode.ToString(),
        ForbidResult => "403",
        null => "200 (value)",
        _ => result.GetType().Name
    };
}
