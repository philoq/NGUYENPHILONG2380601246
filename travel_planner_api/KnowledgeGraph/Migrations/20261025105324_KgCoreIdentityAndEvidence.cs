using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgCoreIdentityAndEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KgContractVersions",
                columns: table => new
                {
                    Version = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RegisteredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgContractVersions", x => x.Version);
                });

            migrationBuilder.CreateTable(
                name: "KgSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKey = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Publisher = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgSources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "KgEntityTypes",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ContractVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Group = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Visibility = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    IsImplemented = table.Column<bool>(type: "bit", nullable: false),
                    RequiredPropertiesJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgEntityTypes", x => new { x.ContractVersion, x.Code });
                    table.ForeignKey(
                        name: "FK_KgEntityTypes_KgContractVersions_ContractVersion",
                        column: x => x.ContractVersion,
                        principalTable: "KgContractVersions",
                        principalColumn: "Version",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgImportRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ContractVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ActorKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RecordsImported = table.Column<int>(type: "int", nullable: false),
                    RecordsUnchanged = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgImportRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgImportRuns_KgContractVersions_ContractVersion",
                        column: x => x.ContractVersion,
                        principalTable: "KgContractVersions",
                        principalColumn: "Version",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgPredicateDefinitions",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ContractVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ValueKind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    IsImplemented = table.Column<bool>(type: "bit", nullable: false),
                    DomainJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RangeJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContextKeysJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OutMin = table.Column<int>(type: "int", nullable: false),
                    OutMax = table.Column<int>(type: "int", nullable: true),
                    UnitCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPredicateDefinitions", x => new { x.ContractVersion, x.Code });
                    table.CheckConstraint("CK_KgPredicates_Count", "[OutMin] >= 0 AND ([OutMax] IS NULL OR [OutMax] >= [OutMin])");
                    table.ForeignKey(
                        name: "FK_KgPredicateDefinitions_KgContractVersions_ContractVersion",
                        column: x => x.ContractVersion,
                        principalTable: "KgContractVersions",
                        principalColumn: "Version",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgSourceDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CanonicalUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgSourceDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgSourceDocuments_KgSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "KgSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgSourcePolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    AllowFetch = table.Column<bool>(type: "bit", nullable: false),
                    AllowStoreMetadata = table.Column<bool>(type: "bit", nullable: false),
                    AllowStoreContent = table.Column<bool>(type: "bit", nullable: false),
                    AllowDisplay = table.Column<bool>(type: "bit", nullable: false),
                    AllowModelInference = table.Column<bool>(type: "bit", nullable: false),
                    AllowEmbedding = table.Column<bool>(type: "bit", nullable: false),
                    AllowTraining = table.Column<bool>(type: "bit", nullable: false),
                    RightsBasis = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgSourcePolicies", x => x.Id);
                    table.CheckConstraint("CK_KgSourcePolicies_Expiry", "[ExpiresAt] IS NULL OR [ExpiresAt] > [RecordedAt]");
                    table.ForeignKey(
                        name: "FK_KgSourcePolicies_KgSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "KgSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TypeCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ContractVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Visibility = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Lifecycle = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgEntities", x => x.Id);
                    table.CheckConstraint("CK_KgEntities_Lifecycle", "[Lifecycle] IN ('active','retired','merged')");
                    table.CheckConstraint("CK_KgEntities_Visibility", "[Visibility] IN ('public','control','private')");
                    table.ForeignKey(
                        name: "FK_KgEntities_KgEntityTypes_ContractVersion_TypeCode",
                        columns: x => new { x.ContractVersion, x.TypeCode },
                        principalTable: "KgEntityTypes",
                        principalColumns: new[] { "ContractVersion", "Code" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgDocumentVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImportRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CaptureKind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReferenceUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LegacyReviewedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RetentionDeadline = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgDocumentVersions", x => x.Id);
                    table.CheckConstraint("CK_KgDocumentVersions_Legacy", "[CaptureKind] <> 'legacy_record' OR [FetchedAt] IS NULL");
                    table.ForeignKey(
                        name: "FK_KgDocumentVersions_KgImportRuns_ImportRunId",
                        column: x => x.ImportRunId,
                        principalTable: "KgImportRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgDocumentVersions_KgSourceDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "KgSourceDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgDocumentVersions_KgSourcePolicies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "KgSourcePolicies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgAccessPoints",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccessKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgAccessPoints", x => x.EntityId);
                    table.ForeignKey(
                        name: "FK_KgAccessPoints_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgAddresses",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayText = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    HouseNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgAddresses", x => x.EntityId);
                    table.ForeignKey(
                        name: "FK_KgAddresses_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgAssertions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PredicateCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ContractVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ObjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ScalarType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    ScalarText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ScalarInteger = table.Column<long>(type: "bigint", nullable: true),
                    UnitCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ContextJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContextHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    KnowledgeClass = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReviewState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    EvidenceStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OriginKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OriginRevision = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ValidTo = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RecordedTo = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgAssertions", x => x.Id);
                    table.CheckConstraint("CK_KgAssertions_Context", "ISJSON([ContextJson]) = 1");
                    table.CheckConstraint("CK_KgAssertions_State", "[ReviewState] IN ('extracted','validated','quarantined','retracted') AND [EvidenceStatus] IN ('supported','conflicting','insufficient') AND [KnowledgeClass] IN ('sourced','derived','planning_assumption','user_report')");
                    table.CheckConstraint("CK_KgAssertions_Time", "([ValidTo] IS NULL OR [ValidFrom] IS NULL OR [ValidTo] > [ValidFrom]) AND ([RecordedTo] IS NULL OR [RecordedTo] >= [RecordedAt])");
                    table.CheckConstraint("CK_KgAssertions_Value", "([ObjectId] IS NOT NULL AND [ScalarType] IS NULL AND [ScalarText] IS NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'text' AND [ScalarText] IS NOT NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'integer' AND [ScalarText] IS NULL AND [ScalarInteger] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_KgAssertions_KgEntities_ObjectId",
                        column: x => x.ObjectId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgAssertions_KgEntities_SubjectId",
                        column: x => x.SubjectId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgAssertions_KgPredicateDefinitions_ContractVersion_PredicateCode",
                        columns: x => new { x.ContractVersion, x.PredicateCode },
                        principalTable: "KgPredicateDefinitions",
                        principalColumns: new[] { "ContractVersion", "Code" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgBusinessBranches",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchKind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgBusinessBranches", x => x.EntityId);
                    table.ForeignKey(
                        name: "FK_KgBusinessBranches_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgExternalIdentifiers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    MappingRole = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DatasetVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgExternalIdentifiers", x => x.Id);
                    table.CheckConstraint("CK_KgExternalIdentifiers_Role", "[MappingRole] IN ('exact','part','related')");
                    table.ForeignKey(
                        name: "FK_KgExternalIdentifiers_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgLegacyBindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegacyTable = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    LegacyId = table.Column<int>(type: "int", nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClassificationBasis = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OriginRevision = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgLegacyBindings", x => x.Id);
                    table.CheckConstraint("CK_KgLegacyBindings_Key", "[LegacyId] > 0 AND [LegacyTable] IN ('Locations','LocationCatalogEntries','Properties')");
                    table.ForeignKey(
                        name: "FK_KgLegacyBindings_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgNames",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    NormalizedText = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    NameKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgNames", x => x.EntityId);
                    table.ForeignKey(
                        name: "FK_KgNames_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgPlaces",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlaceKind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPlaces", x => x.EntityId);
                    table.ForeignKey(
                        name: "FK_KgPlaces_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgPositions",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    Crs = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AccuracyMeters = table.Column<double>(type: "float", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgPositions", x => x.EntityId);
                    table.CheckConstraint("CK_KgPositions_Range", "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180 AND ([AccuracyMeters] IS NULL OR [AccuracyMeters] >= 0) AND [Crs] = 'EPSG:4326'");
                    table.ForeignKey(
                        name: "FK_KgPositions_KgEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "KgEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgEvidenceFragments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Locator = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgEvidenceFragments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgEvidenceFragments_KgDocumentVersions_DocumentVersionId",
                        column: x => x.DocumentVersionId,
                        principalTable: "KgDocumentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgReviewDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssertionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    PolicyVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgReviewDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgReviewDecisions_KgAssertions_AssertionId",
                        column: x => x.AssertionId,
                        principalTable: "KgAssertions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgAssertionEvidence",
                columns: table => new
                {
                    AssertionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Relation = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgAssertionEvidence", x => new { x.AssertionId, x.EvidenceId });
                    table.ForeignKey(
                        name: "FK_KgAssertionEvidence_KgAssertions_AssertionId",
                        column: x => x.AssertionId,
                        principalTable: "KgAssertions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgAssertionEvidence_KgEvidenceFragments_EvidenceId",
                        column: x => x.EvidenceId,
                        principalTable: "KgEvidenceFragments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KgAssertionEvidence_EvidenceId",
                table: "KgAssertionEvidence",
                column: "EvidenceId");

            migrationBuilder.CreateIndex(
                name: "IX_KgAssertions_ContractVersion_PredicateCode",
                table: "KgAssertions",
                columns: new[] { "ContractVersion", "PredicateCode" });

            migrationBuilder.CreateIndex(
                name: "IX_KgAssertions_ObjectId",
                table: "KgAssertions",
                column: "ObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_KgAssertions_OriginKey_OriginRevision",
                table: "KgAssertions",
                columns: new[] { "OriginKey", "OriginRevision" });

            migrationBuilder.CreateIndex(
                name: "IX_KgAssertions_SubjectId_PredicateCode_RecordedTo",
                table: "KgAssertions",
                columns: new[] { "SubjectId", "PredicateCode", "RecordedTo" });

            migrationBuilder.CreateIndex(
                name: "IX_KgDocumentVersions_DocumentId_ContentHash",
                table: "KgDocumentVersions",
                columns: new[] { "DocumentId", "ContentHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgDocumentVersions_ImportRunId",
                table: "KgDocumentVersions",
                column: "ImportRunId");

            migrationBuilder.CreateIndex(
                name: "IX_KgDocumentVersions_PolicyId",
                table: "KgDocumentVersions",
                column: "PolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_KgEntities_ContractVersion_TypeCode",
                table: "KgEntities",
                columns: new[] { "ContractVersion", "TypeCode" });

            migrationBuilder.CreateIndex(
                name: "IX_KgEntities_TypeCode_Visibility",
                table: "KgEntities",
                columns: new[] { "TypeCode", "Visibility" });

            migrationBuilder.CreateIndex(
                name: "IX_KgEvidenceFragments_DocumentVersionId_Locator",
                table: "KgEvidenceFragments",
                columns: new[] { "DocumentVersionId", "Locator" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgExternalIdentifiers_EntityId_Provider_ExternalId_MappingRole",
                table: "KgExternalIdentifiers",
                columns: new[] { "EntityId", "Provider", "ExternalId", "MappingRole" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgImportRuns_ContractVersion",
                table: "KgImportRuns",
                column: "ContractVersion");

            migrationBuilder.CreateIndex(
                name: "IX_KgLegacyBindings_EntityId",
                table: "KgLegacyBindings",
                column: "EntityId");

            migrationBuilder.CreateIndex(
                name: "IX_KgLegacyBindings_LegacyTable_LegacyId",
                table: "KgLegacyBindings",
                columns: new[] { "LegacyTable", "LegacyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgNames_NormalizedText",
                table: "KgNames",
                column: "NormalizedText");

            migrationBuilder.CreateIndex(
                name: "IX_KgReviewDecisions_AssertionId",
                table: "KgReviewDecisions",
                column: "AssertionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgSourceDocuments_SourceId_DocumentKey",
                table: "KgSourceDocuments",
                columns: new[] { "SourceId", "DocumentKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgSourcePolicies_SourceId_Version",
                table: "KgSourcePolicies",
                columns: new[] { "SourceId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgSources_SourceKey",
                table: "KgSources",
                column: "SourceKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KgAccessPoints");

            migrationBuilder.DropTable(
                name: "KgAddresses");

            migrationBuilder.DropTable(
                name: "KgAssertionEvidence");

            migrationBuilder.DropTable(
                name: "KgBusinessBranches");

            migrationBuilder.DropTable(
                name: "KgExternalIdentifiers");

            migrationBuilder.DropTable(
                name: "KgLegacyBindings");

            migrationBuilder.DropTable(
                name: "KgNames");

            migrationBuilder.DropTable(
                name: "KgPlaces");

            migrationBuilder.DropTable(
                name: "KgPositions");

            migrationBuilder.DropTable(
                name: "KgReviewDecisions");

            migrationBuilder.DropTable(
                name: "KgEvidenceFragments");

            migrationBuilder.DropTable(
                name: "KgAssertions");

            migrationBuilder.DropTable(
                name: "KgDocumentVersions");

            migrationBuilder.DropTable(
                name: "KgEntities");

            migrationBuilder.DropTable(
                name: "KgPredicateDefinitions");

            migrationBuilder.DropTable(
                name: "KgImportRuns");

            migrationBuilder.DropTable(
                name: "KgSourceDocuments");

            migrationBuilder.DropTable(
                name: "KgSourcePolicies");

            migrationBuilder.DropTable(
                name: "KgEntityTypes");

            migrationBuilder.DropTable(
                name: "KgSources");

            migrationBuilder.DropTable(
                name: "KgContractVersions");
        }
    }
}
