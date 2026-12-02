using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261112070000_KgAddressDiscovery")]
public sealed class KgAddressDiscoveryMigration:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.CreateTable("KgAddressDiscoveryRuns",t=>new{
            Id=t.Column<Guid>(nullable:false),CatalogId=t.Column<int>(nullable:false),CatalogRevision=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false),
            ActorId=t.Column<int>(nullable:false),CreatedAt=t.Column<DateTime>(nullable:false),ExpiresAt=t.Column<DateTime>(nullable:false),State=t.Column<string>(type:"nvarchar(40)",maxLength:40,nullable:false),
            PayloadJson=t.Column<string>(type:"nvarchar(max)",nullable:false),PayloadHash=t.Column<string>(type:"nvarchar(64)",maxLength:64,nullable:false)
        },constraints:t=>{t.PrimaryKey("PK_KgAddressDiscoveryRuns",r=>r.Id);t.CheckConstraint("CK_KgAddressDiscoveryRuns_Json","ISJSON([PayloadJson])=1");});
        b.CreateIndex("IX_KgAddressDiscoveryRuns_CatalogId_CreatedAt","KgAddressDiscoveryRuns",new[]{"CatalogId","CreatedAt"});
        b.Sql("EXEC(N'CREATE TRIGGER [TR_KgAddressDiscoveryRuns_Immutable] ON [KgAddressDiscoveryRuns] INSTEAD OF UPDATE, DELETE AS BEGIN THROW 51000, ''Address discovery history is immutable.'', 1; END');");
    }
    protected override void Down(MigrationBuilder b)=>b.DropTable("KgAddressDiscoveryRuns");
}
