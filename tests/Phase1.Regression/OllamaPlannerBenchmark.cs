using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class OllamaPlannerBenchmark
{
    private const int Owner = 1;
    private enum Mode { Rules, Ollama, Unavailable }
    private sealed record Scenario(string Key, string Preference, int[] Matches, bool Named = false,
        string Arrival = "10:00", string Departure = "14:00", string CheckIn = "14:00", string CheckOut = "12:00",
        string Pace = "balanced");
    private sealed record Slot(int Day, string Name, string Kind, int Minute, int Length);
    private sealed record RunResult(string Case, Mode Mode, string Method, string? Outcome, string? FailureCode, int Ranked,
        string InputHash, string CandidateHash, string ScheduleHash, long Milliseconds,
        int Matches, int TotalVisits, int TransferMinutes, int UnallocatedLegs,
        string[] Visits, string[] Decisions, string[] Appointments, int SavedSources, int? TripId);

    public static async Task Run(bool focused = false, bool scoreContract = false)
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true)
            .AddEnvironmentVariables().Build();
        var startDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
            DateTimeOffset.UtcNow, "Asia/Ho_Chi_Minh").DateTime).AddDays(1);
        // Fix the rubric before generation. IDs reflect the catalog and its sourced experience descriptions.
        Scenario[] scenarios = [
            new("architecture", "Thích kiến trúc và chụp ảnh công trình.", [3, 4, 8, 10, 11, 13, 14, 19, 31, 36, 37, 38, 40]),
            new("easy-walk", "Thích đi bộ nhẹ và ngắm cảnh ven hồ hoặc vườn hoa.", [1, 9, 18, 19, 35], Pace:"relaxed"),
            new("datanla", "Ưu tiên Thác Datanla trong ngày tham quan trọn vẹn.", [7], Named:true),
            new("late-arrival", "Ưu tiên Thác Prenn. Đi nhẹ gần chỗ ở cuối ngày đến.", [39], Named:true, Arrival:"16:00", CheckIn:"17:00"),
            new("early-departure", "Thích tham quan cảnh quan và đi bộ nhẹ.", [1, 9, 18, 19, 35], Departure:"10:30", CheckOut:"09:00")
        ];
        if (focused && scoreContract) throw new ArgumentException("Select only one benchmark subset.");
        if (scoreContract) scenarios = scenarios.Take(3).ToArray();
        else if (focused) scenarios = scenarios.Take(2).ToArray();
        var results = new List<RunResult>();
        var errors = new List<string>();
        foreach (var scenario in scenarios)
        {
            try
            {
                var rules = await Execute(config, startDate, scenario, Mode.Rules, save:true);
                results.Add(rules);
                if (scoreContract && scenario.Key == "architecture")
                {
                    var savedAcceptedResult = false;
                    for (var trial = 0; trial < 10; trial++)
                    {
                        var attempt = await Execute(config, startDate, scenario, Mode.Ollama, save:!savedAcceptedResult);
                        results.Add(attempt);
                        CheckPair(rules, attempt);
                        savedAcceptedResult |= attempt.TripId.HasValue;
                    }
                    continue;
                }
                var model = await Execute(config, startDate, scenario, Mode.Ollama, save:true);
                results.Add(model);
                CheckPair(rules, model);
                if (focused || model.Outcome != "accepted" || Disagrees(rules, model))
                {
                    var repeatRules = await Execute(config, startDate, scenario, Mode.Rules, save:false);
                    var repeatModel = await Execute(config, startDate, scenario, Mode.Ollama, save:model.Outcome != "accepted");
                    CheckPair(repeatRules, repeatModel);
                    results.AddRange([repeatRules, repeatModel]);
                }
                if (focused && scenario.Key == "architecture")
                {
                    results.Add(await Execute(config, startDate, scenario, Mode.Ollama, save:false));
                    results.Add(await Execute(config, startDate, scenario, Mode.Ollama, save:false));
                }
            }
            catch (Exception ex)
            {
                errors.Add(scenario.Key + ": " + ex.Message);
            }
        }
        var fallback = await Execute(config, startDate, scenarios[0], Mode.Unavailable, save:true);
        var baseline = results.Single(r => r.Case == fallback.Case && r.Mode == Mode.Rules && r.TripId.HasValue);
        CheckPair(baseline, fallback);
        Require(fallback.ScheduleHash == baseline.ScheduleHash, "Fallback differs from the same rules-only schedule.");
        results.Add(fallback);
        if (scoreContract)
        {
            var architecture = results.Where(r => r.Case == "architecture" && r.Mode == Mode.Ollama).ToArray();
            if (architecture.Length != 10 || architecture.Count(r => r.Outcome == "accepted") < 9)
                errors.Add("Architecture: fewer than 9 of 10 score maps were accepted.");
            foreach (var scenario in scenarios.Skip(1))
                if (!results.Any(r => r.Case == scenario.Key && r.Mode == Mode.Ollama && r.Outcome == "accepted" && r.TripId.HasValue))
                    errors.Add(scenario.Key + ": no accepted and reopened model-backed trip.");
        }
        Console.WriteLine("OLLAMA_BENCHMARK " + JsonSerializer.Serialize(new { startDate, scenarios, results, errors }));
    }

    private static bool Disagrees(RunResult a, RunResult b) =>
        a.Matches != b.Matches || a.TotalVisits != b.TotalVisits || a.TransferMinutes != b.TransferMinutes;

    private static void CheckPair(RunResult a, RunResult b) =>
        Require(a.InputHash == b.InputHash && a.CandidateHash == b.CandidateHash && a.Appointments.SequenceEqual(b.Appointments),
            $"{a.Case}: input, candidate pool or appointments differed between runs.");

    private static async Task<RunResult> Execute(IConfiguration settings, DateOnly start, Scenario scenario, Mode mode, bool save)
    {
        var config = new ConfigurationBuilder().AddConfiguration(settings)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Provider"] = mode == Mode.Rules ? "deterministic" : "Ollama" }).Build();
        if (mode == Mode.Ollama)
        {
            var endpoint = new Uri(config["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434");
            Require(endpoint.IsLoopback, "The benchmark requires local Ollama.");
        }
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.ConfigureDatabase(config);
        services.AddApplicationServices();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        if (mode == Mode.Unavailable)
            services.AddHttpClient<GeminiService>().ConfigurePrimaryHttpMessageHandler(() => new UnavailableOllama());
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Owner.ToString())], "LocalPlannerBenchmark")) };
        var accessor = provider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = context;

        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<TravelPlannerDbContext>();
        Require(db.Database.GetDbConnection().Database == "TravelPlannerDB" &&
            await db.Users.AnyAsync(u => u.UserId == Owner && u.Username == "longnqq"), "Unexpected benchmark database or trip owner.");
        var input = new AiItineraryRequest
        {
            Destination = "Đà Lạt", StartDate = start, NumberOfDays = 3, NumberOfPeople = 2, Budget = 4_000_000,
            Preferences = scenario.Preference, Pace = scenario.Pace, ArrivalTime = scenario.Arrival, DepartureTime = scenario.Departure,
            CheckInTime = scenario.CheckIn, CheckOutTime = scenario.CheckOut,
            AccommodationCatalogId = 23, ArrivalCatalogId = 34, DepartureCatalogId = 34
        };
        var planner = sp.GetRequiredService<IAiItineraryService>();
        var stopwatch = Stopwatch.StartNew();
        var plan = await planner.GenerateItineraryAsync(input) ?? throw new Exception($"{scenario.Key}: no plan.");
        stopwatch.Stop();
        var receipt = sp.GetRequiredService<PlanSnapshotService>().Verify(plan.GenerationReceipt, Owner)
            ?? throw new Exception("Missing generation receipt.");
        var selection = plan.KnowledgeSelection ?? throw new Exception("Missing candidate selection.");
        var accepted = receipt.Model?.Outcome == "accepted";
        Require(selection.SelectionMethod == (accepted ? "ollama_bounded_rerank" : "deterministic") &&
            (!accepted || mode == Mode.Ollama) && (mode != Mode.Unavailable || receipt.Model?.Outcome == "failed_or_invalid"),
            $"{scenario.Key}/{mode}: unexpected ranking outcome.");

        var activities = plan.Days.SelectMany(d => d.Destinations.Select(a => (Day:d.DayNumber, Activity:a))).ToArray();
        var slots = activities.Select(x => new Slot(x.Day, x.Activity.LocationName, x.Activity.ActivityType ?? "visit",
            Minutes(x.Activity.ExpectedArrivalTime), x.Activity.DurationMinutes ?? 0)).ToArray();
        var visits = activities.Where(x => x.Activity.ActivityType == "visit").Select(x => x.Activity).ToArray();
        Require(plan.Days.Select(d => d.DayNumber).SequenceEqual([1,2,3]) &&
            visits.Select(v => v.PlaceId ?? v.LocationName).Distinct().Count() == visits.Length &&
            slots.All(x => x.Length > 0 && x.Minute + x.Length <= 1440) &&
            slots.GroupBy(x => x.Day).All(d => d.Zip(d.Skip(1)).All(p => p.First.Minute + p.First.Length <= p.Second.Minute)),
            $"{scenario.Key}/{mode}: invalid days, duplicate visit or overlap.");
        var checkIn = slots.Single(x => x.Name == "Nhận phòng");
        var checkOut = slots.Single(x => x.Name == "Trả phòng");
        var departure = slots.Single(x => x.Name == "Di chuyển ra điểm khởi hành");
        Require(checkIn.Day == 1 && checkIn.Minute >= Minutes(scenario.CheckIn) &&
            checkOut.Day == 3 && checkOut.Minute + checkOut.Length <= Minutes(scenario.CheckOut) &&
            departure.Day == 3 && departure.Length >= 90 && departure.Minute + departure.Length == Minutes(scenario.Departure) &&
            slots.Where(x => x.Day == 1 && x.Kind == "visit").All(x => x.Minute >= checkIn.Minute + checkIn.Length) &&
            (scenario.Pace != "relaxed" || slots.Any(x => x.Kind == "rest")), $"{scenario.Key}/{mode}: protected time violated.");
        var decisions = selection.Candidates.Where(c => scenario.Named && scenario.Matches.Contains(c.CatalogId))
            .Select(c => $"{c.Name} | {c.Decision} | {c.DecisionReason}").ToArray();
        Require(!scenario.Named || decisions.Length == scenario.Matches.Length &&
            !decisions.Any(s => s.Contains("chưa ghi nhận lý do loại cụ thể")), $"{scenario.Key}: missing specific priority decision.");
        var estimate = plan.Estimation ?? throw new Exception("Missing transport estimate.");
        var result = new RunResult(scenario.Key, mode, selection.SelectionMethod, receipt.Model?.Outcome, receipt.Model?.FailureCode, receipt.Model?.ReturnedIds?.Length ?? 0,
            receipt.InputHash, selection.CandidateHash, receipt.ScheduleHash, stopwatch.ElapsedMilliseconds,
            selection.SelectedCatalogIds.Intersect(scenario.Matches).Count(), visits.Length,
            slots.Where(x => x.Name.StartsWith("Di chuyển dự trù:", StringComparison.Ordinal)).Sum(x => x.Length),
            estimate.Days.SelectMany(d => d.Legs).Count(l => l.LowerMinutes == null || l.UpperMinutes == null),
            visits.Select(v => v.LocationName).ToArray(), decisions,
            new[] { checkIn, checkOut, departure }.Select(x => $"{x.Day}/{x.Name}/{x.Minute}/{x.Length}").ToArray(), 0, null);
        if (!save || mode == Mode.Ollama && !accepted) return result;

        var sourceLinks = activities.Where(x => x.Activity.ActivityType == "visit").Select(x => (
            x.Day, x.Activity.LocationName,
            Links: (x.Activity.KnowledgeCheck?.ReferenceHints?.Select(h => h.SourceUrl) ?? []).Append(x.Activity.SourceUrl)
                .OfType<string>().Distinct().ToArray())).ToArray();
        var title = $"Kiểm thử Ollama · {scenario.Key} · {mode}";
        var previous = await (from t in db.Itineraries.AsNoTracking()
            join s in db.PlanSnapshots.AsNoTracking() on t.ItineraryId equals s.ItineraryId
            where t.Title == title && t.OwnerId == Owner && t.IsPublic != true && s.Stage == "generation"
            orderby t.ItineraryId descending
            select new { t.ItineraryId, s.PayloadJson }).Take(5).ToArrayAsync();
        var id = previous.FirstOrDefault(row => JsonSerializer.Deserialize<PlanSnapshotPayload>(row.PayloadJson) is { } prior &&
            prior.InputHash == receipt.InputHash && prior.ScheduleHash == receipt.ScheduleHash &&
            prior.Model?.Outcome == receipt.Model?.Outcome && prior.Model?.FailureCode == receipt.Model?.FailureCode &&
            (mode == Mode.Rules || prior.Model?.Version == receipt.Model?.Version &&
                (prior.Model?.ReturnedIds ?? []).SequenceEqual(receipt.Model?.ReturnedIds ?? [])))?.ItineraryId;
        if (!id.HasValue)
        {
            var payload = JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(plan))!;
            payload.Title = title;
            var saved = JsonSerializer.SerializeToElement(await planner.SaveGeneratedItineraryAsync(
                new AiSaveRequest { StartDate = start.ToDateTime(TimeOnly.MinValue), GeneratedData = payload }, Owner));
            id = saved.GetProperty("ItineraryId").GetInt32();
        }
        await using var readScope = provider.CreateAsyncScope();
        var publicData = await readScope.ServiceProvider.GetRequiredService<IItineraryService>().GetFullItineraryAsync(id.Value, Owner)
            ?? throw new Exception($"Trip #{id} could not be reopened.");
        var savedDays = JsonSerializer.SerializeToElement(publicData).GetProperty("itineraryDays").EnumerateArray().ToArray();
        var savedSlots = savedDays.SelectMany(d => d.GetProperty("itineraryDestinations").EnumerateArray().Select(a => new Slot(
            d.GetProperty("dayNumber").GetInt32(), a.GetProperty("location").GetProperty("name").GetString()!,
            a.GetProperty("activityType").GetString()!, Minutes(a.GetProperty("expectedArrivalTime").GetString()!),
            a.GetProperty("durationMinutes").GetInt32()))).ToArray();
        Require(slots.SequenceEqual(savedSlots), $"Trip #{id} changed the schedule at save.");
        foreach (var row in sourceLinks)
        {
            var notes = savedDays[row.Day-1].GetProperty("itineraryDestinations").EnumerateArray().Single(a =>
                a.GetProperty("location").GetProperty("name").GetString() == row.LocationName).GetProperty("notes").GetString() ?? "";
            Require(row.Links.All(notes.Contains), $"Trip #{id} missing source for {row.LocationName}.");
        }
        var savedTrace = await db.PlanSnapshots.AsNoTracking().SingleAsync(s => s.ItineraryId == id && s.Stage == "generation");
        var savedModel = JsonSerializer.Deserialize<PlanSnapshotPayload>(savedTrace.PayloadJson)?.Model;
        Require(savedModel?.Outcome == receipt.Model?.Outcome && savedModel?.FailureCode == receipt.Model?.FailureCode,
            $"Trip #{id} lost the ranking outcome.");
        return result with { TripId = id, SavedSources = sourceLinks.Sum(row => row.Links.Length) };
    }

    private static int Minutes(string time) => (int)TimeOnly.Parse(time).ToTimeSpan().TotalMinutes;
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class UnavailableOllama : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
