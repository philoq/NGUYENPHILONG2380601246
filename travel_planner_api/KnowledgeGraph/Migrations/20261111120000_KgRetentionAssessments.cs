using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261111120000_KgRetentionAssessments")]
public sealed class KgRetentionAssessments:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgRetentionAssessments",t=>new{
            Id=t.Column<Guid>(nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),RuleVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),
            PreviewToken=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_KgRetentionAssessments",x=>x.Id);t.CheckConstraint("CK_KgRetentionAssessments_Json","ISJSON([PayloadJson])=1");});
        b.CreateIndex("IX_KgRetentionAssessments_ActorId_PreviewToken","KgRetentionAssessments",new[]{"ActorId","PreviewToken"},unique:true);b.CreateIndex("IX_KgRetentionAssessments_CreatedAt","KgRetentionAssessments","CreatedAt");
        b.Sql("EXEC(N'CREATE TRIGGER [TR_KgRetentionAssessments_Immutable] ON [KgRetentionAssessments] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Retention assessment records are immutable.'', 1; END');");
    }
    protected override void Down(MigrationBuilder b)=>b.DropTable("KgRetentionAssessments");
}
