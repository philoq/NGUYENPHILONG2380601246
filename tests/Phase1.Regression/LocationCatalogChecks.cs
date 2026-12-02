using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class LocationCatalogChecks
{
    public static async Task RunAsync()
    {
        var options = new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new TravelPlannerDbContext(options);
        db.Users.AddRange(new User { UserId = 1, Username = "editor", Email = "editor@example.com", PasswordHash = "unused" },
            new User { UserId = 2, Username = "host", Email = "host@example.com", PasswordHash = "unused", IsHost = true });
        db.Locations.Add(new Location { LocationId = 10, Name = "Café Tùng", Address = "Legacy", Description = "AI notes without verification" });
        await db.SaveChangesAsync();
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        void Actor(int id) => context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "Test"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Catalog:EditorUserIds:0"] = "1" }).Build();
        var access = new CatalogAccess(context, config);
        var service = new LocationCatalogService(db, access);
        Actor(1);
        var draft = new CatalogDraft { Name = "Khách sạn thử", Address = "14/2 Đường Ba Tháng Tư, Đà Lạt", City = "Đà Lạt", Kind = "hotel",
            HouseNumber = "14/2", Street = "Ba Tháng Tư", Aliases = new[] { "Test Hotel", "Khach san thu" },
            SourceUrl = "https://example.org/hotel", SourceReviewedOn = new DateOnly(2026, 10, 18), VerificationScope = "name_address", SeedKey = "test:hotel" };
        await service.Import(new(new() { draft }, false), default);
        Check(await db.LocationCatalogEntries.CountAsync() == 0, "Preview must not write");
        await service.Import(new(new() { draft }, true), default);
        Check(await db.LocationCatalogEntries.CountAsync() == 1 && (await service.Search("Test Hotel", null, 10, default)).Count == 0, "Imported entry must remain pending");
        await service.Import(new(new() { draft }, true), default);
        Check(await db.LocationCatalogEntries.CountAsync() == 1 && await db.Locations.CountAsync() == 2, "Reimport must not duplicate or merge legacy rows");
        var entry = await db.LocationCatalogEntries.SingleAsync();
        var stale = entry.Revision;
        await service.Review(entry.Id, new(entry.Revision, "approve", "Test verification of source"), default);
        var aliases = await service.Search("test hotel", "Da Lat", 10, default);
        Check(aliases.Count == 1 && aliases[0].LocationId == entry.LocationId && aliases[0].CoordinateStatus == "unverified", "Approved aliases must resolve local ID without claiming verified coordinates");
        Check((await service.Search("Đường", null, 10, default)).Count == 0, "Generic street word must not return unrelated catalog rows");
        Check((await service.Search("14/2 Đường 3/4, Đà Lạt", "Đà Lạt", 10, default)).Count == 1, "Equivalent street spelling must find exact house");
        Check((await service.Search("142 Đường 3 Tháng 4, Đà Lạt", null, 10, default)).Count == 0, "Different house must not match");
        Check((await service.Search("Café Tùng", null, 10, default)).Count == 0, "Legacy row must not become curated data");
        try { await service.Review(entry.Id, new(stale, "archive", "old revision"), default); throw new Exception("Stale review accepted"); }
        catch (DbUpdateConcurrencyException) { }
        Actor(2);
        Check(!access.IsEditor, "Host must not inherit catalog privileges");
        try { await service.Import(new(new() { draft }, true), default); throw new Exception("Host imported shared data"); }
        catch (UnauthorizedAccessException) { }
        var submitted = await service.Propose(new(draft, entry.Id), default);
        Check(await db.LocationCatalogProposals.CountAsync(p => p.Status == "pending" && p.SubmittedBy == 2) == 1 && entry.Status == "approved", "Proposal must not modify approved entry");
        Actor(1);
        var before = entry.Revision;
        await service.Update(entry.Id, new(before, draft), default);
        Check(entry.Status == "pending" && (await service.Search("Test Hotel", null, 10, default)).Count == 0, "Editing must require review again");
        await service.Review(entry.Id, new(entry.Revision, "approve", "Reviewed edits"), default);
        db.Itineraries.Add(new Itinerary { ItineraryId = 1, OwnerId = 2, Title = "Personal trip" });
        db.ItineraryDays.Add(new ItineraryDay { DayId = 1, ItineraryId = 1, DayNumber = 1 });
        await db.SaveChangesAsync();
        var savedCatalogAddress = entry.Location.Address;
        await new ItineraryDestinationService(db).PostDestinationAsync(new CreateDestinationRequest {
            ItineraryDayId = 1, LocationName = entry.Location.Name, Address = "PRIVATE_OVERRIDE", Latitude = 11.9,
            Longitude = 108.4, ExpectedArrivalTime = "09:00", VisitOrder = 1 }, 2);
        Check(entry.Location.Address == savedCatalogAddress && entry.Location.Latitude == null &&
            await db.ItineraryDestinations.AnyAsync(d => d.LocationId != entry.LocationId), "Trip editing must not overwrite shared catalog coordinates or address");
        db.ItineraryDestinations.Add(new ItineraryDestination { DestinationId = 200, DayId = 1, LocationId = entry.LocationId, VisitOrder = 2 });
        await db.SaveChangesAsync();
        await service.Review(entry.Id, new(entry.Revision, "archive", "Temporarily unavailable"), default);
        Check(await db.Locations.AnyAsync(l => l.LocationId == entry.LocationId) && await db.ItineraryDestinations.AnyAsync(d => d.LocationId == entry.LocationId), "Archive must preserve trip references");
        var count = await db.Locations.CountAsync();
        var invalid = new CatalogDraft { Name = "Missing source", City = "Đà Lạt" };
        var rejectedBatch = JsonSerializer.Serialize(await service.Import(new(new() { draft, invalid }, true), default));
        Check(rejectedBatch.Contains("\"Committed\":false") && await db.Locations.CountAsync() == count, "Invalid batch must write nothing");
        var csv = "Name,Address,City,Kind,SourceUrl,SourceReviewedOn,Aliases\n\"Cafe, test\",\"14/2 Đường 3/4\",Đà Lạt,cafe,https://example.org/cafe,2026-10-18,Alias 1|Alias 2";
        var parsed = CatalogCsvReader.Parse(csv);
        Check(parsed.Count == 1 && parsed[0].Name == "Cafe, test" && parsed[0].Aliases.Length == 2, "CSV must preserve quoted commas and alias lists");
        Check(await db.LocationCatalogAudits.CountAsync(a => a.ActorId == 1) >= 5, "Editor actions must retain audit history");
        Console.WriteLine("PASS: Catalog preview/idempotent import, legacy isolation, approval, aliases, exact addresses, editor/host separation, proposals, revisions, archive and CSV.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
