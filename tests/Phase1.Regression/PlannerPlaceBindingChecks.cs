using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlannerPlaceBindingChecks
{
    public static async Task Run(string? exportFixturePath = null)
    {
        Check(PlannerPlaceBinding.PlaceLabel("Bến xe — 01 Tô Hiến Thành","01 Tô Hiến Thành, Đà Lạt")=="Bến xe, 01 Tô Hiến Thành, Đà Lạt","display joins a repeated exact address only once");
        Check(PlannerPlaceBinding.PlaceLabel("Hotel — 3/9 Đường 3/4","3/90 Đường 3/4, Đà Lạt")=="Hotel — 3/9 Đường 3/4, 3/90 Đường 3/4, Đà Lạt","display does not merge different house or branch numbers");
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.Users.Add(new() { UserId = 1, Username = "synthetic", Email = "test@example.org", PasswordHash = "unused" });
        for (var i = 1; i <= 6; i++)
        {
            db.Locations.Add(new() { LocationId = i, Name = i <= 2 ? "Same branch name" : "Synthetic place " + i,
                Address = "Address " + i, Latitude = i == 6 ? null : 11.94 + i * .001, Longitude = i == 6 ? null : 108.44 });
            db.LocationCatalogEntries.Add(new() { Id = i, LocationId = i, CityKey = i == 5 ? "hanoi" : "dalat", City = "Synthetic",
                Kind = i <= 2 ? "hotel" : i == 3 ? "transport" : "attraction", Status = i == 4 ? "pending" : "approved", IsActive = true,
                SourceUrl = "https://example.org/place", Revision = "test-1" });
        }
        await db.SaveChangesAsync();
        var binding = new PlannerPlaceBinding(db);
        var input = new AiItineraryRequest { Destination = "Đà Lạt", NumberOfDays = 1, NumberOfPeople = 2,
            StartDate = new(2026, 12, 1), AccommodationCatalogId = 2, Accommodation = "FORGED ADDRESS",
            ArrivalCatalogId = 3, DepartureCatalogId = 3 };
        AiItineraryResponse Plan() => new() { Title = "Synthetic selected places", PlanningInput = input,
            SelectedPlaces = new() { new("accommodation", 1, 1, "FORGED", "FORGED", 0, 0, "verified", "", "") },
            Days = new() { new() { DayNumber = 1, Destinations = new() { new() { LocationName = "Same branch name",
                PlaceId = "catalog:2", LocationId = 1, Latitude = 0, Longitude = 0, ExpectedArrivalTime = "09:00", ActivityType = "visit", DurationMinutes = 120 } } } } };
        var plan = Plan();
        await binding.Apply(input, plan);
        Check(plan.SelectedPlaces.Count == 3 && plan.SelectedPlaces[0].LocationId == 2 &&
            input.Accommodation!.Contains("Address 2") && !input.Accommodation.Contains("FORGED"), "explicit branch wins over forged labels and same-name branch");
        Check(plan.SelectedPlaces.Where(p => p.Role != "accommodation").All(p => p.CatalogId == 3),
            "synthetic transport endpoint retains exact arrival/departure ID");
        var point = plan.Days[0].Destinations[0];
        Check(point.LocationId == 2 && point.Latitude == 11.942 && point.Address == "Address 2", "coordinates and location ID come from server catalog");
        point.SourceUrl="https://example.org/forged-source";point.SourceReviewedOn="1900-01-01";
        await binding.Apply(input,plan);
        Check(point.SourceUrl=="https://example.org/place" && point.SourceReviewedOn==null,"bound catalog source replaces stale client source and does not fabricate a missing review date");
        await Reject(() => binding.ResolveInput(new() { Destination = "Đà Lạt", ArrivalCatalogId = 4 }), "pending hidden");
        await Reject(() => binding.ResolveInput(new() { Destination = "Đà Lạt", ArrivalCatalogId = 5 }), "wrong city rejected");
        await Reject(() => binding.ResolveInput(new() { Destination = "Đà Lạt", ArrivalCatalogId = -1 }), "invalid ID rejected");
        await Reject(() => binding.ResolveInput(new() { Destination = "Đà Lạt", ArrivalCatalogId = 3, ArrivalGooglePlaceId = "another-provider-id" }),
            "conflicting provider selections rejected");
        var missing = await binding.ResolveInput(new() { Destination = "Đà Lạt", AccommodationCatalogId = 6 });
        Check(missing.Single().Latitude == null && missing.Single().CoordinateBasis == "unknown", "missing coordinates remain unknown");
        Check((await binding.ResolveInput(new() { Destination = "Đà Lạt", Accommodation = "Same branch name" })).Count == 0,
            "free text does not silently select a branch");
        var mismatch = Plan(); mismatch.Days[0].Destinations[0].LocationName = "Different business";
        await Reject(() => binding.Apply(input, mismatch), "ID cannot override different business name");
        var ambiguous = Plan(); ambiguous.Days[0].Destinations[0].PlaceId = "seed";
        await binding.Apply(input, ambiguous, true);
        Check(ambiguous.Days[0].Destinations[0].LocationId == null && ambiguous.Days[0].Destinations[0].Latitude == null,
            "ambiguous seed not assigned arbitrary branch");
        using var http = new HttpClient();
        var config = new ConfigurationBuilder().Build();
        var ai = new AiItineraryService(db, new GeminiService(http, config));
        var generated = await ai.GenerateItineraryAsync(input);
        Check(generated?.PlanningInput?.AccommodationCatalogId == 2 && generated.SelectedPlaces.Count == 3,
            "real curated generation preserves selected IDs even without KG facade");
        await ai.SaveGeneratedItineraryAsync(new() { GeneratedData = Plan(), StartDate = new(2026, 12, 1) }, 1);
        db.ChangeTracker.Clear();
        var trip = await db.Itineraries.SingleAsync();
        var savedActivity = await db.ItineraryDestinations.SingleAsync();
        Check(savedActivity.DurationMinutes == 120 && savedActivity.ActivityType == "visit" && savedActivity.OpeningHoursStatus == "unknown",
            "save/reload keeps two-hour duration and honest hours status");
        await new ItineraryDestinationService(db).PutItineraryDestinationAsync(savedActivity.DestinationId,
            new() { LocationName = "Same branch name", ExpectedArrivalTime = "09:00:00", VisitOrder = 1, Address = "Address 2", DurationMinutes = 90 }, 1);
        Check(savedActivity.DurationMinutes == 90 && savedActivity.LocationId == 2,
            "duration-only edit preserves exact catalog branch");
        await new ItineraryDestinationService(db).PutItineraryDestinationAsync(savedActivity.DestinationId,
            new() { LocationName = "Same branch name", ExpectedArrivalTime = "10:00:00", VisitOrder = 1, Address = "Address 2" }, 1);
        Check(savedActivity.DurationMinutes == 90 && savedActivity.OpeningHoursStatus == null,
            "legacy update preserves duration and clears stale hours status");
        var context = PlannerPlaceBinding.ReadContext(trip.AiPlanningInputJson);
        Check(context?.Input.AccommodationCatalogId == 2 && context.SelectedPlaces.Count == 3 &&
            context.SelectedPlaces[0].Latitude == 11.942 && (await db.ItineraryDestinations.SingleAsync()).LocationId == 2,
            "save/reload retains selected anchors and exact POI foreign key");
        var full = await new ItineraryService(db, config, new GeminiService(http, config), new WeatherService(http)).GetFullItineraryAsync(trip.ItineraryId, 1);
        Check(JsonSerializer.Serialize(full).Contains("aiPlanningContext"), "owner can reopen planning context");
        if (exportFixturePath != null)
            await File.WriteAllTextAsync(exportFixturePath, JsonSerializer.Serialize(full,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));
        trip.IsPublic = true; await db.SaveChangesAsync();
        var viewer = await new ItineraryService(db, config, new GeminiService(http, config), new WeatherService(http)).GetFullItineraryAsync(trip.ItineraryId, 99);
        Check(JsonSerializer.Serialize(viewer).Contains("\"aiPlanningContext\":null"), "public viewer cannot read private anchor context");
        var entry = await db.LocationCatalogEntries.SingleAsync(e => e.Id == 2); entry.Status = "pending";
        await db.SaveChangesAsync();
        await Reject(() => ai.SaveGeneratedItineraryAsync(new() { GeneratedData = Plan() }, 1), "revoked selection rejected on save");
        Check(await db.Itineraries.CountAsync() == 1, "rejected save creates no extra trip");
        Check(PlannerPlaceBinding.ReadContext(null) == null, "old trips without context remain readable");
        Console.WriteLine("PASS: KG-4 estimate phase 1 identity binding/save regression (synthetic InMemory data only).");
    }
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    private static async Task Reject(Func<Task> action, string message)
    {
        try { await action(); } catch (ArgumentException) { Console.WriteLine("PASS: " + message); return; }
        throw new Exception("Expected rejection: " + message);
    }
}
