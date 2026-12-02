using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261112030000_KgSupplementStaging")]
public sealed class KgSupplementStagingMigration:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgSupplementRuns",t=>new{Id=t.Column<Guid>(nullable:false),DocumentVersionId=t.Column<Guid>(nullable:false),CatalogId=t.Column<int>(nullable:false),
            CatalogRevision=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),PreviewToken=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),ParserVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),RuleVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_KgSupplementRuns",x=>x.Id);t.CheckConstraint("CK_KgSupplementRuns_Json","ISJSON([PayloadJson])=1");t.ForeignKey("FK_KgSupplementRuns_KgDocumentVersions_DocumentVersionId",x=>x.DocumentVersionId,"KgDocumentVersions","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgSupplementRuns_CatalogId_PreviewToken","KgSupplementRuns",new[]{"CatalogId","PreviewToken"},unique:true);b.CreateIndex("IX_KgSupplementRuns_DocumentVersionId","KgSupplementRuns","DocumentVersionId");b.CreateIndex("IX_KgSupplementRuns_CreatedAt","KgSupplementRuns","CreatedAt");
        b.CreateTable("KgSupplementProposals",t=>new{Id=t.Column<Guid>(nullable:false),RunId=t.Column<Guid>(nullable:false),ExternalId=t.Column<string>(type:"nvarchar(40)",maxLength:40,nullable:false),State=t.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
            t.PrimaryKey("PK_KgSupplementProposals",x=>x.Id);t.CheckConstraint("CK_KgSupplementProposals_Json","ISJSON([PayloadJson])=1");t.CheckConstraint("CK_KgSupplementProposals_State","[State] IN ('pending_review','held_ambiguous','held_conflict','held_incomplete')");t.ForeignKey("FK_KgSupplementProposals_KgSupplementRuns_RunId",x=>x.RunId,"KgSupplementRuns","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgSupplementProposals_RunId_ExternalId","KgSupplementProposals",new[]{"RunId","ExternalId"},unique:true);
        foreach(var table in new[]{"KgSupplementRuns","KgSupplementProposals"})b.Sql($"EXEC(N'CREATE TRIGGER [TR_{table}_Immutable] ON [{table}] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Supplement history is immutable.'', 1; END');");
    }
    protected override void Down(MigrationBuilder b){b.DropTable("KgSupplementProposals");b.DropTable("KgSupplementRuns");}
}
