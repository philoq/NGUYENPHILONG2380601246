using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext)), Migration("20261130090000_AddBookingItinerary")]
public sealed class AddBookingItinerary : Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.AddColumn<int>("ItineraryId", "AccommodationBookings", nullable: true);
        b.AddColumn<DateTime>("ItinerarySyncedAt", "AccommodationBookings", nullable: true);
        b.AddColumn<TimeOnly>("CheckInTime", "AccommodationBookings", type: "time", nullable: true);
        b.AddColumn<TimeOnly>("CheckOutTime", "AccommodationBookings", type: "time", nullable: true);
        b.CreateIndex("IX_AccommodationBookings_ItineraryId", "AccommodationBookings", "ItineraryId");
        b.AddForeignKey("FK_AccommodationBookings_Itineraries_ItineraryId", "AccommodationBookings", "ItineraryId", "Itineraries", principalColumn: "ItineraryId", onDelete: ReferentialAction.SetNull);
    }

    protected override void Down(MigrationBuilder b)
    {
        b.DropForeignKey("FK_AccommodationBookings_Itineraries_ItineraryId", "AccommodationBookings");
        b.DropIndex("IX_AccommodationBookings_ItineraryId", "AccommodationBookings");
        foreach (var name in new[] { "ItineraryId", "ItinerarySyncedAt", "CheckInTime", "CheckOutTime" })
            b.DropColumn(name, "AccommodationBookings");
    }
}
