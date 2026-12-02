using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext)), Migration("20261130100000_AddItineraryProvince")]
public sealed class AddItineraryProvince : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        => migrationBuilder.AddColumn<string>("ProvinceCode", "Itineraries", maxLength: 32, nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.DropColumn("ProvinceCode", "Itineraries");
}
