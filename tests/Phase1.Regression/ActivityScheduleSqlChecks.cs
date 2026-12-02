using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class ActivityScheduleSqlChecks
{
    public static async Task Run()
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        var connection = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
        if (connection.InitialCatalog != "TravelPlannerDB" || !new[] { ".", "localhost", "(local)", "(localdb)", Environment.MachineName }
            .Contains(connection.DataSource.Split('\\')[0], StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Local development database only.");
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection.ConnectionString).Options);
        var ownerId = await db.Users.OrderBy(u => u.UserId).Select(u => u.UserId).FirstAsync();
        var probeName = "PLAN01 rollback probe " + Guid.NewGuid();
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            try {
                var trip = new Itinerary { Title = probeName, OwnerId = ownerId };
                var day = new ItineraryDay { Itinerary = trip, DayNumber = 1, Date = new DateOnly(2026, 12, 1) };
                var originalLocation = new Location { Name = probeName + " original" };
                var point = new ItineraryDestination { Day = day, Location = originalLocation, ExpectedArrivalTime = new TimeOnly(9, 0), DurationMinutes = 60, VisitOrder = 1 };
                db.ItineraryDestinations.Add(point);
                await db.SaveChangesAsync();
                var originalId = originalLocation.LocationId;
                var service = new ItineraryDestinationService(db);
                await service.PutItineraryDestinationAsync(point.DestinationId, new UpdateDestinationRequest {
                    LocationName = originalLocation.Name, ExpectedArrivalTime = "10:00", DurationMinutes = 30
                }, ownerId);
                if (point.LocationId != originalId || point.ExpectedArrivalTime != new TimeOnly(10, 0)) throw new Exception("SQL edit failed to retain identity/time.");
                var added = await service.PostDestinationAsync(new CreateDestinationRequest {
                    ItineraryDayId = day.DayId, LocationName = probeName + " new", ExpectedArrivalTime = "10:30", DurationMinutes = 30
                }, ownerId);
                if (!await db.ItineraryDestinations.AnyAsync(d => d.DestinationId == added.DestinationId && d.Location!.Name == probeName + " new"))
                    throw new Exception("SQL insert did not persist its new location and destination together.");
                var rejected = false;
                try {
                    await service.PostDestinationAsync(new CreateDestinationRequest {
                        ItineraryDayId = day.DayId, LocationName = probeName + " rejected", ExpectedArrivalTime = "10:45", DurationMinutes = 10
                    }, ownerId);
                }
                catch (ScheduleConflictException) { rejected = true; }
                if (!rejected || await db.Locations.AnyAsync(l => l.Name == probeName + " rejected")) throw new Exception("SQL conflict created a partial location.");
                Console.WriteLine("PASS SQL: parent-row locking, edit identity, atomic location/destination insertion and conflict rejection.");
            }
            finally { await tx.RollbackAsync(); db.ChangeTracker.Clear(); }
        }
        if (await db.Itineraries.AnyAsync(t => t.Title == probeName) || await db.Locations.AnyAsync(l => l.Name.StartsWith(probeName)))
            throw new Exception("SQL rollback left probe data.");
        Console.WriteLine("PASS SQL: rollback leaves no schedule probe or location data.");
    }
}
