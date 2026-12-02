using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;
namespace TravelPlannerAPI.Migrations;
[DbContext(typeof(TravelPlannerDbContext)),Migration("20261110110000_AddPlanSnapshots")]
public sealed class AddPlanSnapshots:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("PlanSnapshots",columns:t=>new{
            Id=t.Column<Guid>(nullable:false),ItineraryId=t.Column<int>(nullable:false),ActorId=t.Column<int>(nullable:false),
            Stage=t.Column<string>(type:"nvarchar(24)",maxLength:24,nullable:false),ParentId=t.Column<Guid>(nullable:true),
            CapturedAt=t.Column<DateTimeOffset>(nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),
            PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_PlanSnapshots",x=>x.Id);t.ForeignKey("FK_PlanSnapshots_Itineraries",x=>x.ItineraryId,"Itineraries","ItineraryId",onDelete:ReferentialAction.Cascade);});
        b.CreateIndex("IX_PlanSnapshots_ItineraryId_CapturedAt","PlanSnapshots",new[]{"ItineraryId","CapturedAt"});
        b.Sql("EXEC(N'CREATE TRIGGER dbo.TR_PlanSnapshots_Immutable ON dbo.PlanSnapshots INSTEAD OF UPDATE AS BEGIN THROW 51053, ''Plan snapshots are immutable; append a new snapshot.'', 1; END;');");
    }
    protected override void Down(MigrationBuilder b)=>b.DropTable("PlanSnapshots");
}
