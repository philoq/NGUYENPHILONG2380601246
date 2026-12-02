using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261112050000_KgPlaceQualityDiscovery")]
public sealed class KgPlaceQualityDiscovery:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgPlaceQualityTasks",t=>new{Id=t.Column<Guid>(nullable:false),TaskKey=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),CatalogId=t.Column<int>(nullable:false),CatalogRevision=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
            t.PrimaryKey("PK_KgPlaceQualityTasks",x=>x.Id);t.CheckConstraint("CK_KgPlaceQualityTasks_Json","ISJSON([PayloadJson])=1");});
        b.CreateIndex("IX_KgPlaceQualityTasks_TaskKey","KgPlaceQualityTasks","TaskKey",unique:true);b.CreateIndex("IX_KgPlaceQualityTasks_CatalogId_CreatedAt","KgPlaceQualityTasks",new[]{"CatalogId","CreatedAt"});
        b.CreateTable("KgPlaceQualityAttempts",t=>new{Id=t.Column<Guid>(nullable:false),TaskId=t.Column<Guid>(nullable:false),Number=t.Column<int>(nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),RetryAt=t.Column<DateTime>(nullable:true),StagingRunId=t.Column<Guid>(nullable:true),State=t.Column<string>(type:"nvarchar(20)",maxLength:20,nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
            t.PrimaryKey("PK_KgPlaceQualityAttempts",x=>x.Id);t.CheckConstraint("CK_KgPlaceQualityAttempts_Json","ISJSON([PayloadJson])=1");t.CheckConstraint("CK_KgPlaceQualityAttempts_State","[State] IN ('needs_review','held','retry','blocked','obsolete') AND [Number] BETWEEN 1 AND 3");
            t.ForeignKey("FK_KgPlaceQualityAttempts_KgPlaceQualityTasks_TaskId",x=>x.TaskId,"KgPlaceQualityTasks","Id",onDelete:ReferentialAction.Restrict);
            t.ForeignKey("FK_KgPlaceQualityAttempts_KgSupplementRuns_StagingRunId",x=>x.StagingRunId,"KgSupplementRuns","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgPlaceQualityAttempts_TaskId_Number","KgPlaceQualityAttempts",new[]{"TaskId","Number"},unique:true);b.CreateIndex("IX_KgPlaceQualityAttempts_State_RetryAt","KgPlaceQualityAttempts",new[]{"State","RetryAt"});b.CreateIndex("IX_KgPlaceQualityAttempts_StagingRunId","KgPlaceQualityAttempts","StagingRunId");
        foreach(var table in new[]{"KgPlaceQualityTasks","KgPlaceQualityAttempts"})b.Sql($"EXEC(N'CREATE TRIGGER [TR_{table}_Immutable] ON [{table}] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Quality discovery history is immutable.'', 1; END');");
    }
    protected override void Down(MigrationBuilder b){b.DropTable("KgPlaceQualityAttempts");b.DropTable("KgPlaceQualityTasks");}
}
