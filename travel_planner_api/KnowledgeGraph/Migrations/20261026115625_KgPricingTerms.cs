using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgPricingTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KgPriceTerms",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScopeEntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ServiceScope = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EligibilityState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ComponentsState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FeesState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    QuantityBasis = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AlternativeKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Capacity = table.Column<int>(type: "int", nullable: true),
                    UseFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    UseUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    BookingFrom = table.Column<DateTime>(type: "datetime2", nullable: true),
                    BookingUntil = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Timezone = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ComponentCount = table.Column<int>(type: "int", nullable: false),
                    EligibilityCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPriceTerms", x => x.EntityId);
                    table.CheckConstraint("CK_KgPriceTerms_Keys", "LEN([ItemKey])>0 AND [ItemKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND LEN([ServiceScope])>0 AND [ServiceScope] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND ([AlternativeKey] IS NULL OR LEN([AlternativeKey])>0 AND [AlternativeKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%')");
                    table.CheckConstraint("CK_KgPriceTerms_State", "[EligibilityState] IN ('unknown','unrestricted','rules') AND [ComponentsState] IN ('unknown','complete') AND [FeesState] IN ('unknown','complete') AND [QuantityBasis] IN ('unknown','person','group','room_night','vehicle','trip') AND ([Capacity] IS NULL OR [Capacity] BETWEEN 1 AND 10000) AND [ComponentCount] BETWEEN 0 AND 100 AND (([EligibilityState]='rules' AND [EligibilityCount] BETWEEN 1 AND 100) OR ([EligibilityState]<>'rules' AND [EligibilityCount]=0))");
                    table.CheckConstraint("CK_KgPriceTerms_Time", "LEN([Timezone])>0 AND ([UseFrom] IS NULL OR [UseFrom]>'0001-01-01') AND ([UseUntil] IS NULL OR [UseUntil]>'0001-01-01') AND ([UseFrom] IS NULL OR [UseUntil] IS NULL OR [UseUntil]>[UseFrom]) AND ([BookingFrom] IS NULL OR [BookingFrom]>'0001-01-01') AND ([BookingUntil] IS NULL OR [BookingUntil]>'0001-01-01') AND ([BookingFrom] IS NULL OR [BookingUntil] IS NULL OR [BookingUntil]>[BookingFrom])");
                    table.ForeignKey(
                        name: "FK_KgPriceTerms_KgEntities_ScopeEntityId",
                        column: x => x.ScopeEntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgPriceTerms_KgPriceOffers_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgPriceOffers",
                        principalColumn: "EntityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgPriceComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PriceEntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComponentKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPriceComponents", x => x.Id);
                    table.CheckConstraint("CK_KgPriceComponents_Value", "LEN([ComponentKey])>0 AND [ComponentKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-z0-9_:.-]%' AND [Role] IN ('included','excluded','required_extra') AND [Quantity] BETWEEN 1 AND 10000");
                    table.ForeignKey(
                        name: "FK_KgPriceComponents_KgPriceTerms_PriceEntityId",
                        column: x => x.PriceEntityId,
                        principalTable: "KgPriceTerms",
                        principalColumn: "EntityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KgPriceComponents_PriceEntityId_ComponentKey",
                table: "KgPriceComponents",
                columns: new[] { "PriceEntityId", "ComponentKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgPriceTerms_ScopeEntityId_ItemKey",
                table: "KgPriceTerms",
                columns: new[] { "ScopeEntityId", "ItemKey" });
            AddPricingGuards(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RemovePricingGuards(migrationBuilder);
            migrationBuilder.DropTable(
                name: "KgPriceComponents");

            migrationBuilder.DropTable(
                name: "KgPriceTerms");
        }
    }
}
