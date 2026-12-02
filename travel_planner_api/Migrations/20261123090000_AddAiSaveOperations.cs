using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;
[DbContext(typeof(TravelPlannerDbContext)), Migration("20261123090000_AddAiSaveOperations")]
public sealed class AddAiSaveOperations : Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("AiSaveOperations", columns: t => new {
            UserId = t.Column<int>(nullable: false), RequestId = t.Column<Guid>(nullable: false),
            RequestHash = t.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            ItineraryId = t.Column<int>(nullable: true), CreatedAt = t.Column<DateTimeOffset>(nullable: false)
        }, constraints: t => {
            t.PrimaryKey("PK_AiSaveOperations", o => new { o.UserId, o.RequestId });
            t.ForeignKey("FK_AiSaveOperations_Itineraries_ItineraryId", o => o.ItineraryId, "Itineraries", "ItineraryId", onDelete: ReferentialAction.SetNull);
            t.ForeignKey("FK_AiSaveOperations_Users_UserId", o => o.UserId, "Users", "UserId", onDelete: ReferentialAction.Cascade);
        });
        b.CreateIndex("IX_AiSaveOperations_ItineraryId", "AiSaveOperations", "ItineraryId");
    }
    protected override void Down(MigrationBuilder b) => b.DropTable("AiSaveOperations");
}
