using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TravelPlannerAPI.KnowledgeGraph.Migrations;
[DbContext(typeof(KnowledgeGraphDbContext)),Migration("20261112060000_KgQualityClassificationV2")]
public sealed class KgQualityClassificationV2:Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.DropCheckConstraint("CK_KgPlaceQualityAttempts_State","KgPlaceQualityAttempts");
        b.AddCheckConstraint("CK_KgPlaceQualityAttempts_State","KgPlaceQualityAttempts","[State] IN ('needs_review','held','retry','blocked','obsolete','unchanged') AND [Number] BETWEEN 1 AND 3");
    }
    protected override void Down(MigrationBuilder b)
    {
        b.DropCheckConstraint("CK_KgPlaceQualityAttempts_State","KgPlaceQualityAttempts");
        b.AddCheckConstraint("CK_KgPlaceQualityAttempts_State","KgPlaceQualityAttempts","[State] IN ('needs_review','held','retry','blocked','obsolete') AND [Number] BETWEEN 1 AND 3");
    }
}
