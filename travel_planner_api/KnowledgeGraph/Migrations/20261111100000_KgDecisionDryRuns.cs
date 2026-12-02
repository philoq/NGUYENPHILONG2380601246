using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261111100000_KgDecisionDryRuns")]
public sealed class KgDecisionDryRuns:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgDecisionRuns",t=>new{
            Id=t.Column<Guid>(nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),
            RuleVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),RuleHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),
            PreviewToken=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),
            PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),ServiceIdentity=t.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false)},
            constraints:t=>{t.PrimaryKey("PK_KgDecisionRuns",x=>x.Id);t.CheckConstraint("CK_KgDecisionRuns_Json","ISJSON([PayloadJson])=1");});
        b.CreateIndex("IX_KgDecisionRuns_ActorId_PreviewToken","KgDecisionRuns",new[]{"ActorId","PreviewToken"},unique:true);
        b.CreateIndex("IX_KgDecisionRuns_CreatedAt","KgDecisionRuns","CreatedAt");
        b.CreateTable("KgDecisionRetractions",t=>new{
            Id=t.Column<Guid>(nullable:false),RunId=t.Column<Guid>(nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),
            Note=t.Column<string>(type:"nvarchar(1000)",maxLength:1000,nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_KgDecisionRetractions",x=>x.Id);
                t.ForeignKey("FK_KgDecisionRetractions_KgDecisionRuns_RunId",x=>x.RunId,"KgDecisionRuns","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgDecisionRetractions_RunId","KgDecisionRetractions","RunId",unique:true);
        foreach(var table in new[]{"KgDecisionRuns","KgDecisionRetractions"})
            b.Sql($"EXEC(N'CREATE TRIGGER [TR_{table}_Immutable] ON [{table}] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Decision audit records are immutable.'', 1; END');");
    }
    protected override void Down(MigrationBuilder b){b.DropTable("KgDecisionRetractions");b.DropTable("KgDecisionRuns");}
}
