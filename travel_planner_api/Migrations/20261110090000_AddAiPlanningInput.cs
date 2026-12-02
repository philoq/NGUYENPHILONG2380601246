using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext))]
[Migration("20261110090000_AddAiPlanningInput")]
public class AddAiPlanningInput : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        IF COL_LENGTH(N'dbo.Itineraries', N'AiPlanningInputJson') IS NULL
            ALTER TABLE dbo.Itineraries ADD AiPlanningInputJson nvarchar(max) NULL;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("AiPlanningInputJson", "Itineraries");
}
