using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgPricingAsciiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_KgPriceTerms_Keys",
                table: "KgPriceTerms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KgPriceComponents_Value",
                table: "KgPriceComponents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KgPriceTerms_Keys",
                table: "KgPriceTerms",
                sql: "LEN([ItemKey])>0 AND [ItemKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND LEN([ServiceScope])>0 AND [ServiceScope] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND ([AlternativeKey] IS NULL OR LEN([AlternativeKey])>0 AND [AlternativeKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KgPriceComponents_Value",
                table: "KgPriceComponents",
                sql: "LEN([ComponentKey])>0 AND [ComponentKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND [Role] IN ('included','excluded','required_extra') AND [Quantity] BETWEEN 1 AND 10000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_KgPriceTerms_Keys",
                table: "KgPriceTerms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KgPriceComponents_Value",
                table: "KgPriceComponents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KgPriceTerms_Keys",
                table: "KgPriceTerms",
                sql: "LEN([ItemKey])>0 AND [ItemKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND LEN([ServiceScope])>0 AND [ServiceScope] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND ([AlternativeKey] IS NULL OR LEN([AlternativeKey])>0 AND [AlternativeKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KgPriceComponents_Value",
                table: "KgPriceComponents",
                sql: "LEN([ComponentKey])>0 AND [ComponentKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND [Role] IN ('included','excluded','required_extra') AND [Quantity] BETWEEN 1 AND 10000");
        }
    }
}
