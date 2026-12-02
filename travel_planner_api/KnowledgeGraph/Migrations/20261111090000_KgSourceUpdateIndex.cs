using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261111090000_KgSourceUpdateIndex")]
public sealed class KgSourceUpdateIndex:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgSourceLinks",t=>new{
            Id=t.Column<Guid>(nullable:false),SourceId=t.Column<Guid>(nullable:false),ExternalId=t.Column<string>(type:"nvarchar(30)",maxLength:30,nullable:false),
            EntityType=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),EntityId=t.Column<Guid>(nullable:false),CatalogId=t.Column<int>(nullable:false),
            ScopeCode=t.Column<string>(type:"nvarchar(50)",maxLength:50,nullable:false),State=t.Column<string>(type:"nvarchar(20)",maxLength:20,nullable:false),
            BaselineCandidateId=t.Column<Guid>(nullable:false),BaselineDocumentVersionId=t.Column<Guid>(nullable:false),
            BaselineSourceRevision=t.Column<string>(type:"nvarchar(40)",maxLength:40,nullable:false),ParserVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),
            ReceiptAuditId=t.Column<int>(nullable:false),ReceiptHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),
            CatalogRevision=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),RuleVersion=t.Column<string>(type:"nvarchar(60)",maxLength:60,nullable:false),
            IndexedBy=t.Column<int>(nullable:false),IndexedAt=t.Column<DateTime>(nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_KgSourceLinks",x=>x.Id);t.CheckConstraint("CK_KgSourceLinks_State","[State] IN ('active','retracted')");
                t.ForeignKey("FK_KgSourceLinks_KgSources_SourceId",x=>x.SourceId,"KgSources","Id",onDelete:ReferentialAction.Restrict);
                t.ForeignKey("FK_KgSourceLinks_KgEntities_EntityId",x=>x.EntityId,"KgEntities","Id",onDelete:ReferentialAction.Restrict);
                t.ForeignKey("FK_KgSourceLinks_KgStagedEntities_BaselineCandidateId",x=>x.BaselineCandidateId,"KgStagedEntities","Id",onDelete:ReferentialAction.Restrict);
                t.ForeignKey("FK_KgSourceLinks_KgDocumentVersions_BaselineDocumentVersionId",x=>x.BaselineDocumentVersionId,"KgDocumentVersions","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgSourceLinks_SourceId_ExternalId_EntityType","KgSourceLinks",new[]{"SourceId","ExternalId","EntityType"},unique:true);
        b.CreateIndex("IX_KgSourceLinks_ReceiptAuditId","KgSourceLinks","ReceiptAuditId",unique:true);
        b.CreateIndex("IX_KgSourceLinks_ScopeCode_State_CatalogId","KgSourceLinks",new[]{"ScopeCode","State","CatalogId"});
        foreach(var column in new[]{"EntityId","BaselineCandidateId","BaselineDocumentVersionId"})b.CreateIndex("IX_KgSourceLinks_"+column,"KgSourceLinks",column);
    }
    protected override void Down(MigrationBuilder b)=>b.DropTable("KgSourceLinks");
}
