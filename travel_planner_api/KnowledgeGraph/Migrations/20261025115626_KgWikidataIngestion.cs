using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgWikidataIngestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CanonicalUrl",
                table: "KgSourceDocuments",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000);

            migrationBuilder.CreateTable(
                name: "KgExtractionRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SourceRevision = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ParserVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    SchemaVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ExtractedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DiagnosticsJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgExtractionRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgExtractionRuns_KgDocumentVersions_DocumentVersionId",
                        column: x => x.DocumentVersionId,
                        principalTable: "KgDocumentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgIngestionJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImportRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedBy = table.Column<int>(type: "int", nullable: false),
                    ScopeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Limit = table.Column<int>(type: "int", nullable: false),
                    ParserVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ManifestJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DiscoveryVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    DiscoveryAttempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseToken = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Revision = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgIngestionJobs", x => x.Id);
                    table.CheckConstraint("CK_KgIngestionJobs_Limit", "[Limit] BETWEEN 1 AND 30 AND [DiscoveryAttempts] BETWEEN 0 AND 3");
                    table.CheckConstraint("CK_KgIngestionJobs_Manifest", "[ManifestJson] IS NULL OR ISJSON([ManifestJson]) = 1");
                    table.CheckConstraint("CK_KgIngestionJobs_State", "[Status] IN ('queued','running','retry_wait','completed','completed_with_errors','failed','cancelled')");
                    table.ForeignKey(
                        name: "FK_KgIngestionJobs_KgDocumentVersions_DiscoveryVersionId",
                        column: x => x.DiscoveryVersionId,
                        principalTable: "KgDocumentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgIngestionJobs_KgImportRuns_ImportRunId",
                        column: x => x.ImportRunId,
                        principalTable: "KgImportRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgIngestionJobs_KgSourcePolicies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "KgSourcePolicies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgIngestionJobs_KgSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "KgSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgStagedEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExtractionRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SourceRevision = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ParserVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DiagnosticsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgStagedEntities", x => x.Id);
                    table.CheckConstraint("CK_KgStagedEntities_Status", "[Status] IN ('pending','quarantined')");
                    table.ForeignKey(
                        name: "FK_KgStagedEntities_KgDocumentVersions_DocumentVersionId",
                        column: x => x.DocumentVersionId,
                        principalTable: "KgDocumentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgStagedEntities_KgExtractionRuns_ExtractionRunId",
                        column: x => x.ExtractionRunId,
                        principalTable: "KgExtractionRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgStagedEntities_KgSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "KgSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgFetchAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    RequestUrl = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    HttpStatus = table.Column<int>(type: "int", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    BytesReceived = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RetryAfter = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DocumentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgFetchAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KgFetchAttempts_KgDocumentVersions_DocumentVersionId",
                        column: x => x.DocumentVersionId,
                        principalTable: "KgDocumentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgFetchAttempts_KgIngestionJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "KgIngestionJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgIngestionItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CandidateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgIngestionItems", x => x.Id);
                    table.CheckConstraint("CK_KgIngestionItems_Attempts", "[Attempts] BETWEEN 0 AND 3 AND [Sequence] BETWEEN 0 AND 29");
                    table.CheckConstraint("CK_KgIngestionItems_State", "[Status] IN ('pending','completed','unchanged','quarantined','failed')");
                    table.ForeignKey(
                        name: "FK_KgIngestionItems_KgIngestionJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "KgIngestionJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgIngestionItems_KgStagedEntities_CandidateId",
                        column: x => x.CandidateId,
                        principalTable: "KgStagedEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "KgStagedFacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CandidateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FieldCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ValueJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValueHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DiagnosticsJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KgStagedFacts", x => x.Id);
                    table.CheckConstraint("CK_KgStagedFacts_Field", "[FieldCode] IN ('name','alias','address','coordinate','instance_of') AND [Status] IN ('pending','quarantined')");
                    table.CheckConstraint("CK_KgStagedFacts_Json", "ISJSON([ValueJson]) = 1 AND ISJSON([DiagnosticsJson]) = 1");
                    table.ForeignKey(
                        name: "FK_KgStagedFacts_KgEvidenceFragments_EvidenceId",
                        column: x => x.EvidenceId,
                        principalTable: "KgEvidenceFragments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_KgStagedFacts_KgStagedEntities_CandidateId",
                        column: x => x.CandidateId,
                        principalTable: "KgStagedEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KgExtractionRuns_DocumentVersionId",
                table: "KgExtractionRuns",
                column: "DocumentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgFetchAttempts_DocumentVersionId",
                table: "KgFetchAttempts",
                column: "DocumentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgFetchAttempts_JobId_CompletedAt",
                table: "KgFetchAttempts",
                columns: new[] { "JobId", "CompletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionItems_CandidateId",
                table: "KgIngestionItems",
                column: "CandidateId");

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionItems_JobId_ExternalId",
                table: "KgIngestionItems",
                columns: new[] { "JobId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionItems_JobId_Sequence",
                table: "KgIngestionItems",
                columns: new[] { "JobId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionJobs_DiscoveryVersionId",
                table: "KgIngestionJobs",
                column: "DiscoveryVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionJobs_ImportRunId",
                table: "KgIngestionJobs",
                column: "ImportRunId");

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionJobs_PolicyId",
                table: "KgIngestionJobs",
                column: "PolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionJobs_SourceId_ScopeCode",
                table: "KgIngestionJobs",
                columns: new[] { "SourceId", "ScopeCode" },
                unique: true,
                filter: "[CompletedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_KgIngestionJobs_Status_NextAttemptAt_CreatedAt",
                table: "KgIngestionJobs",
                columns: new[] { "Status", "NextAttemptAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedEntities_DocumentVersionId",
                table: "KgStagedEntities",
                column: "DocumentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedEntities_ExtractionRunId",
                table: "KgStagedEntities",
                column: "ExtractionRunId");

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedEntities_SourceId_ExternalId_SourceRevision_ParserVersion",
                table: "KgStagedEntities",
                columns: new[] { "SourceId", "ExternalId", "SourceRevision", "ParserVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedEntities_Status_CreatedAt",
                table: "KgStagedEntities",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedFacts_CandidateId_FieldCode_ValueHash",
                table: "KgStagedFacts",
                columns: new[] { "CandidateId", "FieldCode", "ValueHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KgStagedFacts_EvidenceId",
                table: "KgStagedFacts",
                column: "EvidenceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KgFetchAttempts");

            migrationBuilder.DropTable(
                name: "KgIngestionItems");

            migrationBuilder.DropTable(
                name: "KgStagedFacts");

            migrationBuilder.DropTable(
                name: "KgIngestionJobs");

            migrationBuilder.DropTable(
                name: "KgStagedEntities");

            migrationBuilder.DropTable(
                name: "KgExtractionRuns");

            migrationBuilder.AlterColumn<string>(
                name: "CanonicalUrl",
                table: "KgSourceDocuments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000);
        }
    }
}
