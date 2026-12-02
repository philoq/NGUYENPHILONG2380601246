using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext)), Migration("20261130110000_LinkBookingActivities")]
public sealed class LinkBookingActivities : Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.AddColumn<int>("StayBookingId", "ItineraryDestinations", nullable: true);
        b.AddColumn<bool>("IsCancelled", "ItineraryDestinations", nullable: false, defaultValue: false);
        // Backfill only uniquely identifiable pairs from earlier booking syncs.
        b.Sql("""
            WITH candidates AS (
                SELECT a.DestinationId, b.BookingId, b.Status, l.Name,
                    COUNT(*) OVER (PARTITION BY a.DestinationId) AS BookingMatches,
                    COUNT(*) OVER (PARTITION BY b.BookingId, l.Name) AS ActivityMatches
                FROM dbo.AccommodationBookings b
                JOIN dbo.Properties p ON p.PropertyId = b.PropertyId
                JOIN dbo.ItineraryDays d ON d.ItineraryId = b.ItineraryId
                JOIN dbo.ItineraryDestinations a ON a.DayId = d.DayId
                JOIN dbo.Locations l ON l.LocationId = a.LocationId
                WHERE b.ItinerarySyncedAt IS NOT NULL AND a.ActivityType = 'logistics'
                  AND a.Notes = p.Name AND l.Address = p.Address
                  AND ((l.Name = N'Nhận phòng' AND d.Date = CAST(b.CheckInDate AS date)
                        AND a.ExpectedArrivalTime = b.CheckInTime)
                    OR (l.Name = N'Trả phòng' AND d.Date = CAST(b.CheckOutDate AS date)
                        AND a.ExpectedArrivalTime = b.CheckOutTime))
            ), pairs AS (
                SELECT *, COUNT(*) OVER (PARTITION BY BookingId) AS PairSize
                FROM candidates WHERE BookingMatches = 1 AND ActivityMatches = 1
            )
            UPDATE a SET StayBookingId = p.BookingId,
                IsCancelled = CASE WHEN p.Status = 'Cancelled' THEN 1 ELSE 0 END
            FROM dbo.ItineraryDestinations a JOIN pairs p ON p.DestinationId = a.DestinationId
            WHERE p.PairSize = 2;
            """);
    }

    protected override void Down(MigrationBuilder b)
    {
        b.DropColumn("StayBookingId", "ItineraryDestinations");
        b.DropColumn("IsCancelled", "ItineraryDestinations");
    }
}
