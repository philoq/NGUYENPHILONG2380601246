using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgOperationalContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KgAdmissionPolicies",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ServiceScope = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    VisitorAccess = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Conditions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgAdmissionPolicies", x => x.EntityId);
                    table.CheckConstraint("CK_KgAdmissionPolicies_Access", "LEN([ServiceScope])>0 AND [VisitorAccess] IN ('unknown','allowed','restricted','not_allowed') AND ([VisitorAccess]<>'restricted' OR LEN([Conditions])>0 AND [Conditions] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_KgAdmissionPolicies_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgEligibilityRules",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RuleVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    MinAge = table.Column<int>(type: "int", nullable: true),
                    MaxAge = table.Column<int>(type: "int", nullable: true),
                    MinHeightCm = table.Column<int>(type: "int", nullable: true),
                    MaxHeightCm = table.Column<int>(type: "int", nullable: true),
                    MinPeople = table.Column<int>(type: "int", nullable: true),
                    MaxPeople = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgEligibilityRules", x => x.EntityId);
                    table.CheckConstraint("CK_KgEligibilityRules_Bounds", "LEN([RuleVersion])>0 AND ([MinAge] IS NULL OR [MinAge] BETWEEN 0 AND 150) AND ([MaxAge] IS NULL OR [MaxAge] BETWEEN 0 AND 150) AND ([MinAge] IS NULL OR [MaxAge] IS NULL OR [MinAge]<=[MaxAge]) AND ([MinHeightCm] IS NULL OR [MinHeightCm] BETWEEN 0 AND 300) AND ([MaxHeightCm] IS NULL OR [MaxHeightCm] BETWEEN 0 AND 300) AND ([MinHeightCm] IS NULL OR [MaxHeightCm] IS NULL OR [MinHeightCm]<=[MaxHeightCm]) AND ([MinPeople] IS NULL OR [MinPeople] BETWEEN 1 AND 10000) AND ([MaxPeople] IS NULL OR [MaxPeople] BETWEEN 1 AND 10000) AND ([MinPeople] IS NULL OR [MaxPeople] IS NULL OR [MinPeople]<=[MaxPeople]) AND COALESCE([MinAge],[MaxAge],[MinHeightCm],[MaxHeightCm],[MinPeople],[MaxPeople]) IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_KgEligibilityRules_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgOpeningSchedules",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Timezone = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ServiceScope = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Pattern = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    WindowCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgOpeningSchedules", x => x.EntityId);
                    table.CheckConstraint("CK_KgOpeningSchedules_Pattern", "[Pattern] IN ('unknown','weekly','always_open','closed') AND LEN([ServiceScope])>0 AND LEN([Timezone])>0 AND (([Pattern]='weekly' AND [WindowCount]>0 AND [WindowCount]<=100) OR ([Pattern]<>'weekly' AND [WindowCount]=0))");
                    table.ForeignKey(
                        name: "FK_KgOpeningSchedules_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgOpeningWindows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerEntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Weekday = table.Column<int>(type: "int", nullable: true),
                    StartMinute = table.Column<int>(type: "int", nullable: false),
                    EndMinute = table.Column<int>(type: "int", nullable: false),
                    LastAdmissionMinute = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgOpeningWindows", x => x.Id);
                    table.CheckConstraint("CK_KgOpeningWindows_Time", "([Weekday] IS NULL OR [Weekday] BETWEEN 0 AND 6) AND [StartMinute] BETWEEN 0 AND 1439 AND [EndMinute]>[StartMinute] AND [EndMinute]<=[StartMinute]+1440 AND ([LastAdmissionMinute] IS NULL OR ([LastAdmissionMinute]>=[StartMinute] AND [LastAdmissionMinute]<[EndMinute]))");
                    table.ForeignKey(
                        name: "FK_KgOpeningWindows_KgEntities_OwnerEntityId",
                        column: x => x.OwnerEntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgOperationalStatuses",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ObservedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgOperationalStatuses", x => x.EntityId);
                    table.CheckConstraint("CK_KgOperationalStatuses_State", "[Status] IN ('unknown','operating','temporarily_closed','permanently_closed') AND [ObservedAt]>'0001-01-01'");
                    table.ForeignKey(
                        name: "FK_KgOperationalStatuses_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgPriceOffers",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Item = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ChargeUnit = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PriceKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UpperAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ParticipantCategory = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Tax = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Inclusions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    BookingChannel = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Mandatory = table.Column<bool>(type: "bit", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPriceOffers", x => x.EntityId);
                    table.CheckConstraint("CK_KgPriceOffers_Units", "LEN([Item])>0 AND LEN([Inclusions])>0 AND [CurrencyCode] IN ('VND','USD','EUR') AND [ChargeUnit] IN ('per_person','per_group','per_room_per_night','per_vehicle','per_trip') AND [PriceKind] IN ('exact','range','from','estimate') AND [Amount]>=0 AND (([PriceKind]='range' AND [UpperAmount] IS NOT NULL AND [UpperAmount]>=[Amount]) OR ([PriceKind]<>'range' AND [UpperAmount] IS NULL)) AND [ParticipantCategory] IN ('unknown','all','adult','child') AND [Basis] IN ('listed','quote','planning_estimate') AND (([PriceKind]='estimate' AND [Basis]='planning_estimate') OR ([PriceKind]<>'estimate' AND [Basis]<>'planning_estimate')) AND [Tax] IN ('unknown','included','excluded')");
                    table.ForeignKey(
                        name: "FK_KgPriceOffers_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgRouteEstimates",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ProfileVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    TrafficContext = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DataVersion = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    FromPositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToPositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DistanceMeters = table.Column<double>(type: "float", nullable: true),
                    RawSeconds = table.Column<double>(type: "float", nullable: true),
                    FromSnapMeters = table.Column<double>(type: "float", nullable: true),
                    ToSnapMeters = table.Column<double>(type: "float", nullable: true),
                    BufferSeconds = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgRouteEstimates", x => x.EntityId);
                    table.CheckConstraint("CK_KgRouteEstimates_Metrics", "[Status] IN ('routed','no_route','timeout','unknown') AND LEN([Provider])>0 AND LEN([ProfileVersion])>0 AND [CheckedAt]>'0001-01-01' AND [TrafficContext] IN ('unknown','static','live') AND [BufferSeconds] BETWEEN 0 AND 86400 AND (([Status]='routed' AND [DistanceMeters] IS NOT NULL AND [DistanceMeters]>=0 AND [RawSeconds] IS NOT NULL AND [RawSeconds]>=0 AND [FromSnapMeters] IS NOT NULL AND [FromSnapMeters]>=0 AND [ToSnapMeters] IS NOT NULL AND [ToSnapMeters]>=0) OR ([Status]<>'routed' AND [DistanceMeters] IS NULL AND [RawSeconds] IS NULL AND [FromSnapMeters] IS NULL AND [ToSnapMeters] IS NULL AND [BufferSeconds]=0))");
                    table.ForeignKey(
                        name: "FK_KgRouteEstimates_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgRouteEstimates_KgPositions_FromPositionId",
                        column: x => x.FromPositionId,
                        principalTable: "KgPositions",
                        principalColumn: "EntityId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgRouteEstimates_KgPositions_ToPositionId",
                        column: x => x.ToPositionId,
                        principalTable: "KgPositions",
                        principalColumn: "EntityId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgScheduleExceptions",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExceptionKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    WindowCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgScheduleExceptions", x => x.EntityId);
                    table.CheckConstraint("CK_KgScheduleExceptions_Kind", "[ExceptionKind] IN ('closed','custom') AND [Priority] BETWEEN 0 AND 1000 AND [LocalDate]>'0001-01-01' AND (([ExceptionKind]='custom' AND [WindowCount]>0 AND [WindowCount]<=100) OR ([ExceptionKind]='closed' AND [WindowCount]=0))");
                    table.ForeignKey(
                        name: "FK_KgScheduleExceptions_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgTravelModes",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ProfileVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgTravelModes", x => x.EntityId);
                    table.CheckConstraint("CK_KgTravelModes_Mode", "[Mode] IN ('car','motorbike','foot') AND LEN([ProfileVersion])>0");
                    table.ForeignKey(
                        name: "FK_KgTravelModes_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KgOpeningWindows_OwnerEntityId_Weekday_StartMinute",
                table: "KgOpeningWindows",
                columns: new[] { "OwnerEntityId", "Weekday", "StartMinute" },
                unique: true,
                filter: "[Weekday] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_KgRouteEstimates_FromPositionId",
                table: "KgRouteEstimates",
                column: "FromPositionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgRouteEstimates_ToPositionId",
                table: "KgRouteEstimates",
                column: "ToPositionId");
            AddOperationalGuards(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Once facts use 1.1, reverting requires an explicit data migration, not deleting their history.
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.KgEntities WHERE ContractVersion='1.1.0') OR EXISTS (SELECT 1 FROM dbo.KgAssertions WHERE ContractVersion='1.1.0') THROW 51006, 'KG 1.1 history exists; destructive downgrade is blocked.', 1;");
            migrationBuilder.Sql(AssertionGuard(false));
            migrationBuilder.DropTable(
                name: "KgAdmissionPolicies");

            migrationBuilder.DropTable(
                name: "KgEligibilityRules");

            migrationBuilder.DropTable(
                name: "KgOpeningSchedules");

            migrationBuilder.DropTable(
                name: "KgOpeningWindows");

            migrationBuilder.DropTable(
                name: "KgOperationalStatuses");

            migrationBuilder.DropTable(
                name: "KgPriceOffers");

            migrationBuilder.DropTable(
                name: "KgRouteEstimates");

            migrationBuilder.DropTable(
                name: "KgScheduleExceptions");

            migrationBuilder.DropTable(
                name: "KgTravelModes");
        }
    }
}
