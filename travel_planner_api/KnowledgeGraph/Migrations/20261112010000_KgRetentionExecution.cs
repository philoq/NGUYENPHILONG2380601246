using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261112010000_KgRetentionExecution")]
public sealed class KgRetentionExecutionMigration:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgRetentionErasures",t=>new{Id=t.Column<Guid>(nullable:false),VersionId=t.Column<Guid>(nullable:false),ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),
            ContentHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)},constraints:t=>{
                t.PrimaryKey("PK_KgRetentionErasures",x=>x.Id);t.CheckConstraint("CK_KgRetentionErasures_Json","ISJSON([PayloadJson])=1");
                t.ForeignKey("FK_KgRetentionErasures_KgDocumentVersions_VersionId",x=>x.VersionId,"KgDocumentVersions","Id",onDelete:ReferentialAction.Restrict);});
        b.CreateIndex("IX_KgRetentionErasures_VersionId","KgRetentionErasures","VersionId",unique:true);
        b.Sql("EXEC(N'CREATE TRIGGER [TR_KgRetentionErasures_Immutable] ON [KgRetentionErasures] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Retention erasure receipts are immutable.'', 1; END');");
        b.Sql("""
            EXEC(N'CREATE TRIGGER [TR_KgDocumentVersions_Retention] ON [KgDocumentVersions] AFTER UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS(SELECT Id,DocumentId,PolicyId,ImportRunId,ContentHash,CaptureKind,ReferenceUrl,RecordedAt,FetchedAt,LegacyReviewedOn,RetentionDeadline FROM deleted
                    EXCEPT SELECT Id,DocumentId,PolicyId,ImportRunId,ContentHash,CaptureKind,ReferenceUrl,RecordedAt,FetchedAt,LegacyReviewedOn,RetentionDeadline FROM inserted)
                    THROW 51000, ''Document identity and metadata are immutable.'', 1;
                IF EXISTS(SELECT 1 FROM deleted d JOIN inserted i ON i.Id=d.Id WHERE
                    d.ContentJson IS NULL OR i.ContentJson IS NOT NULL OR d.RetentionDeadline IS NULL OR d.RetentionDeadline>SYSUTCDATETIME() OR
                    NOT EXISTS(SELECT 1 FROM KgRetentionErasures a WHERE a.VersionId=d.Id AND a.ContentHash=d.ContentHash))
                    THROW 51000, ''Only expired payload erasure with a receipt is allowed.'', 1;
            END');
            """);
    }
    protected override void Down(MigrationBuilder b){b.Sql("DROP TRIGGER IF EXISTS [TR_KgDocumentVersions_Retention]");b.DropTable("KgRetentionErasures");}
}
