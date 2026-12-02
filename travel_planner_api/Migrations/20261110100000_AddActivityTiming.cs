using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext))]
[Migration("20261110100000_AddActivityTiming")]
public class AddActivityTiming : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        IF COL_LENGTH(N'dbo.ItineraryDestinations', N'DurationMinutes') IS NULL
            ALTER TABLE dbo.ItineraryDestinations ADD DurationMinutes int NULL;
        IF COL_LENGTH(N'dbo.ItineraryDestinations', N'ActivityType') IS NULL
            ALTER TABLE dbo.ItineraryDestinations ADD ActivityType nvarchar(32) NULL;
        IF COL_LENGTH(N'dbo.ItineraryDestinations', N'OpeningHoursStatus') IS NULL
            ALTER TABLE dbo.ItineraryDestinations ADD OpeningHoursStatus nvarchar(16) NULL;
        """);
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("DurationMinutes", "ItineraryDestinations");
        migrationBuilder.DropColumn("ActivityType", "ItineraryDestinations");
        migrationBuilder.DropColumn("OpeningHoursStatus", "ItineraryDestinations");
    }
}
