using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class ActivityScheduleHttpChecks
{
    public static async Task Run(IServiceProvider services, HttpClient owner)
    {
        var historyId = Guid.NewGuid();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var input = new AiItineraryRequest { Destination = "Đà Lạt", StartDate = new(2026, 12, 1), NumberOfDays = 3,
                ArrivalTime = "10:00", DepartureTime = "14:00", CheckInTime = "14:00", CheckOutTime = "11:00" };
            db.Itineraries.AddRange(new Itinerary { ItineraryId = 2000, OwnerId = 1, Title = "Schedule test", AiPlanningInputJson =
                JsonSerializer.Serialize(new AiPlanningContext(input, new(), new AiTripEstimate { ScheduleStatus = "current" })) },
                new Itinerary { ItineraryId = 2100, OwnerId = 2, Title = "Shared place identity test" });
            for (var i = 0; i < 3; i++) db.ItineraryDays.Add(new ItineraryDay { DayId = 2000 + i, ItineraryId = 2000, DayNumber = i + 1, Date = new DateOnly(2026, 12, 1).AddDays(i) });
            db.ItineraryDays.Add(new ItineraryDay { DayId = 2100, ItineraryId = 2100, DayNumber = 1 });
            void SeedActivity(int id, int day, string name, int hour, int minute, int? duration, string type = "visit")
            {
                db.Locations.Add(new Location { LocationId = id, Name = name, Address = "Original address" });
                db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = id, DayId = day, LocationId = id,
                    ExpectedArrivalTime = new(hour, minute), DurationMinutes = duration, ActivityType = type, OpeningHoursStatus = "open", VisitOrder = id });
            }
            SeedActivity(2000, 2000, "Café Tùng", 15, 0, 60);
            SeedActivity(2001, 2000, "Ăn trưa", 12, 0, 60, "meal");
            SeedActivity(2002, 2000, "Nhận phòng", 14, 0, 30, "logistics");
            SeedActivity(2003, 2002, "Trả phòng", 10, 30, 30, "logistics");
            SeedActivity(2004, 2002, "Di chuyển ra điểm khởi hành", 12, 30, 90, "logistics");
            SeedActivity(2005, 2000, "Đến Đà Lạt", 10, 0, 60, "logistics");
            SeedActivity(2010, 2000, "Hoạt động qua đêm", 23, 30, 90);
            SeedActivity(2020, 2001, "Hoạt động cũ chưa có thời lượng", 14, 0, null);
            db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = 2100, DayId = 2100, LocationId = 2000, VisitOrder = 1 });
            db.PlanSnapshots.Add(new PlanSnapshot { Id = historyId, ItineraryId = 2000, ActorId = 1, Stage = "save_only", PayloadHash = "history", PayloadJson = "{\"immutable\":true}" });
            await db.SaveChangesAsync();
        }
        object Edit(string time, int? duration = 60, string name = "Café Tùng") => new { LocationName = name, ExpectedArrivalTime = time, DurationMinutes = duration, VisitOrder = 1 };
        object Add(int day, string time, int? duration, string name = "Manual activity") => new { ItineraryDayId = day, LocationName = name, ExpectedArrivalTime = time, DurationMinutes = duration, VisitOrder = 99 };
        const string path = "/api/ItineraryDestinations";
        foreach (var time in new[] { "-01:00", "24:00", "09:99", "09:00:60", "not-a-time", "" })
            await Expect(owner.PutAsJsonAsync(path + "/2000", Edit(time)), HttpStatusCode.BadRequest, "reject invalid time " + time);
        foreach (var duration in new[] { -1, 0, 1441 })
            await Expect(owner.PutAsJsonAsync(path + "/2000", Edit("15:00", duration)), HttpStatusCode.BadRequest, "reject invalid duration " + duration);
        using (var conflict = await owner.PutAsJsonAsync(path + "/2000", Edit("12:30", name: "Must not create orphan")))
        {
            Check(conflict.StatusCode == HttpStatusCode.Conflict, "edit overlapping lunch is rejected");
            using var json = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());
            Check(json.RootElement.GetProperty("code").GetString() == "schedule_conflict" &&
                json.RootElement.GetProperty("message").GetString()!.Contains("Ăn trưa"), "conflict names the occupied activity and has a machine code");
        }
        await Expect(owner.PutAsJsonAsync(path + "/2000", Edit("13:45")), HttpStatusCode.Conflict, "cannot overlap check-in appointment");
        await Expect(owner.PutAsJsonAsync(path + "/2000", Edit("09:00")), HttpStatusCode.Conflict, "cannot schedule before saved arrival");
        await Expect(owner.PutAsJsonAsync(path + "/2002", Edit("13:00", 30, "Renaming cannot bypass check-in")), HttpStatusCode.Conflict, "cannot move check-in before hotel's earliest time");
        await Expect(owner.PutAsJsonAsync(path + "/2003", Edit("11:00", 30, "Renaming cannot bypass checkout")), HttpStatusCode.Conflict, "checkout must finish by saved hotel deadline");
        await Expect(owner.PutAsJsonAsync(path + "/2002", Edit("14:00", 30, "Disguised hotel marker")), HttpStatusCode.BadRequest,
            "valid-time rename cannot erase a hotel marker and bypass a later edit");
        await Expect(owner.PostAsJsonAsync(path, Add(2002, "15:00", 30)), HttpStatusCode.Conflict, "cannot add activity after departure even outside any occupied interval");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var point = await db.ItineraryDestinations.SingleAsync(d => d.DestinationId == 2000);
            Check(point.ExpectedArrivalTime == new TimeOnly(15, 0) && point.DurationMinutes == 60 && point.OpeningHoursStatus == "open" &&
                !await db.Locations.AnyAsync(l => l.Name == "Must not create orphan"), "conflicting edit leaves time, duration, provenance and locations unchanged");
        }
        await Expect(owner.PutAsJsonAsync(path + "/2000", Edit("14:30", 30)), HttpStatusCode.OK, "half-open boundary immediately after check-in is legal");
        await Expect(owner.PutAsJsonAsync(path + "/2000", Edit("14:30", null, "A separate manual identity")), HttpStatusCode.OK, "omitting duration preserves existing value");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var point = await db.ItineraryDestinations.SingleAsync(d => d.DestinationId == 2000);
            Check(point.DurationMinutes == 30 && point.LocationId != 2000 && point.OpeningHoursStatus == null, "successful edit retains duration and invalidates dated opening-hours result");
            Check((await db.Locations.FindAsync(2000))!.Name == "Café Tùng" && (await db.ItineraryDestinations.FindAsync(2100))!.LocationId == 2000,
                "editing a place cannot mutate another trip's shared location");
            var trip = await db.Itineraries.SingleAsync(t => t.ItineraryId == 2000);
            Check(PlannerPlaceBinding.ReadContext(trip.AiPlanningInputJson)!.Estimation!.ScheduleStatus == "outdated", "manual edit invalidates old estimates");
            Check((await db.PlanSnapshots.FindAsync(historyId))!.PayloadJson == "{\"immutable\":true}" && await db.PlanSnapshots.CountAsync(s => s.ItineraryId == 2000) == 1,
                "manual edit does not rewrite or append historical decision snapshots");
        }
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "00:30", 10)), HttpStatusCode.Conflict, "cross-midnight overlap is rejected across different days");
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "01:00", 60)), HttpStatusCode.OK, "exact boundary after overnight activity is legal");
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "13:30", 60)), HttpStatusCode.Conflict, "known interval may not cover an unknown-duration activity's start");
        using (var partial = await owner.PostAsJsonAsync(path, Add(2001, "15:00", null)))
        {
            Check(partial.IsSuccessStatusCode, "legacy request without duration can still save without guessing");
            using var json = JsonDocument.Parse(await partial.Content.ReadAsStringAsync());
            Check(json.RootElement.GetProperty("checkStatus").GetString() == "partial" && json.RootElement.GetProperty("warnings").GetArrayLength() > 0,
                "missing duration is explicitly partial, never fully checked");
        }
        var concurrent = await Task.WhenAll(owner.PostAsJsonAsync(path, Add(2001, "18:00", 60, "Concurrent A")), owner.PostAsJsonAsync(path, Add(2001, "18:30", 60, "Concurrent B")));
        try {
            Check(concurrent.Count(r => r.StatusCode == HttpStatusCode.OK) == 1 && concurrent.Count(r => r.StatusCode == HttpStatusCode.Conflict) == 1,
                "concurrent overlapping inserts cannot both pass validation");
        } finally { foreach (var response in concurrent) response.Dispose(); }
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "20:00:30", 1)), HttpStatusCode.OK, "seconds precision is accepted");
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "20:01:30", 1)), HttpStatusCode.OK, "seconds boundary is legal");
        await Expect(owner.PostAsJsonAsync(path, Add(2001, "20:01:29", 1)), HttpStatusCode.Conflict, "one-second overlap is rejected");

        using var other = new HttpClient { BaseAddress = owner.BaseAddress };
        using var login = await other.PostAsJsonAsync("/api/Users/login", new { Username = "outsider", PasswordHash = "TestPassword123!" });
        using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginJson.RootElement.GetProperty("token").GetString());
        await Expect(other.PutAsJsonAsync(path + "/2000", Edit("14:30", 30)), HttpStatusCode.Forbidden, "outsider cannot edit even a non-conflicting interval");
        await Expect(other.PostAsJsonAsync(path, Add(2001, "21:00", 30)), HttpStatusCode.Forbidden, "outsider cannot create an activity");
        using (var legacy = await other.PostAsJsonAsync(path, Add(2100, "08:00", 30, "Legacy date probe")))
        {
            Check(legacy.IsSuccessStatusCode, "undated legacy day remains editable by its owner");
            using var json = JsonDocument.Parse(await legacy.Content.ReadAsStringAsync());
            Check(json.RootElement.GetProperty("checkStatus").GetString() == "partial", "missing legacy date/time does not claim a complete check");
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            db.ItineraryMembers.Add(new ItineraryMember { ItineraryId = 2000, UserId = 2, Role = "Deputy", Status = "Accepted" });
            await db.SaveChangesAsync();
        }
        await Expect(other.PutAsJsonAsync(path + "/2000", Edit("14:30", 30, "A separate manual identity")), HttpStatusCode.OK, "accepted deputy can make a valid edit");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            (await db.ItineraryMembers.SingleAsync(m => m.ItineraryId == 2000 && m.UserId == 2)).Role = "Member";
            await db.SaveChangesAsync();
        }
        await Expect(other.PutAsJsonAsync(path + "/2000", Edit("14:30", 30)), HttpStatusCode.Forbidden, "ordinary accepted member cannot edit the schedule");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            var member = await db.ItineraryMembers.SingleAsync(m => m.ItineraryId == 2000 && m.UserId == 2);
            member.Role = "Deputy"; member.Status = "Pending";
            await db.SaveChangesAsync();
        }
        await Expect(other.PutAsJsonAsync(path + "/2000", Edit("14:30", 30)), HttpStatusCode.Forbidden, "pending deputy cannot edit the schedule");
        await Expect(owner.DeleteAsync(path + "/2000"), HttpStatusCode.OK, "deleting an activity still works with schedule locking");
        Console.WriteLine("Activity schedule HTTP checks passed.");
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
