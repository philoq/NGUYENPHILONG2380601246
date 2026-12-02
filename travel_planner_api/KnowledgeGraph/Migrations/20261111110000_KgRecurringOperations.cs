using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261111110000_KgRecurringOperations")]
public sealed class KgRecurringOperations:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgScheduleStates",t=>new{
            Key=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),LastTickAt=t.Column<DateTime>(nullable:false),LastEnqueuedAt=t.Column<DateTime>(nullable:true),
            LastSuccessAt=t.Column<DateTime>(nullable:true),NextDueAt=t.Column<DateTime>(nullable:false),LastJobId=t.Column<Guid>(nullable:true),Cursor=t.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:true),
            Outcome=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),LastBlockCode=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:true),ConfigurationHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),Revision=t.Column<string>(type:"nvarchar(32)",maxLength:32,nullable:false)},
            constraints:t=>t.PrimaryKey("PK_KgScheduleStates",x=>x.Key));
        b.CreateTable("KgWorkerStates",t=>new{
            Key=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),InstanceId=t.Column<string>(type:"nvarchar(32)",maxLength:32,nullable:false),LastHeartbeatAt=t.Column<DateTime>(nullable:false),
            LastCycleCompletedAt=t.Column<DateTime>(nullable:true),Outcome=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false)},constraints:t=>t.PrimaryKey("PK_KgWorkerStates",x=>x.Key));
    }
    protected override void Down(MigrationBuilder b){b.DropTable("KgWorkerStates");b.DropTable("KgScheduleStates");}
}
