using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.KnowledgeGraph.Migrations
{
    /// <inheritdoc />
    public partial class KgCoreInvariantGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgAssertions_CoreContract ON dbo.KgAssertions AFTER INSERT, UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) AND
                       (UPDATE(Id) OR UPDATE(SubjectId) OR UPDATE(ObjectId) OR UPDATE(PredicateCode) OR UPDATE(ContractVersion)
                        OR UPDATE(ScalarType) OR UPDATE(ScalarText) OR UPDATE(ScalarInteger) OR UPDATE(UnitCode)
                        OR UPDATE(ContextJson) OR UPDATE(ContextHash) OR UPDATE(KnowledgeClass) OR UPDATE(ReviewState)
                        OR UPDATE(EvidenceStatus) OR UPDATE(OriginKey) OR UPDATE(OriginRevision) OR UPDATE(ValidFrom)
                        OR UPDATE(ValidTo) OR UPDATE(RecordedAt))
                        THROW 51001, ''KG assertions are immutable; create a new version.'', 1;
                    IF EXISTS (SELECT 1 FROM deleted d JOIN inserted i ON i.Id = d.Id
                               WHERE d.RecordedTo IS NOT NULL AND (i.RecordedTo IS NULL OR i.RecordedTo <> d.RecordedTo))
                        THROW 51005, ''KG closed history cannot be reopened or rewritten.'', 1;
                    IF EXISTS (
                        SELECT 1 FROM inserted i
                        JOIN dbo.KgEntities s ON s.Id = i.SubjectId
                        JOIN dbo.KgPredicateDefinitions p ON p.Code = i.PredicateCode AND p.ContractVersion = i.ContractVersion
                        LEFT JOIN dbo.KgEntities o ON o.Id = i.ObjectId
                        WHERE p.IsImplemented = 0 OR s.Visibility = ''private'' OR o.Visibility = ''private''
                           OR s.ContractVersion <> i.ContractVersion OR (o.Id IS NOT NULL AND o.ContractVersion <> i.ContractVersion)
                           OR NOT EXISTS (SELECT 1 FROM OPENJSON(p.DomainJson) d WHERE d.value = s.TypeCode)
                           OR (i.ObjectId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM OPENJSON(p.RangeJson) r WHERE r.value = o.TypeCode))
                           OR ISNULL(i.ScalarType, ''entity'') <> p.ValueKind
                           OR ISNULL(i.UnitCode, '''') <> ISNULL(p.UnitCode, '''')
                           OR LEFT(LTRIM(i.ContextJson),1) <> ''{''
                           OR EXISTS (SELECT 1 FROM OPENJSON(p.ContextKeysJson) c WHERE NULLIF(JSON_VALUE(i.ContextJson, ''$.'' + c.value), '''') IS NULL)
                           OR (i.PredicateCode IN (''PLANNING_AREA_LABEL'',''SUGGESTED_VISIT_MINUTES'') AND i.KnowledgeClass <> ''planning_assumption'')
                           OR (i.PredicateCode = ''SUGGESTED_VISIT_MINUTES'' AND i.ScalarInteger NOT BETWEEN 5 AND 720)
                    ) THROW 51002, ''KG predicate domain/range, context, unit or scope is invalid.'', 1;
                END');
                """);
            foreach (var (table, type) in new[] { ("KgPlaces", "Place"), ("KgBusinessBranches", "BusinessBranch"), ("KgNames", "NameVariant"),
                ("KgAddresses", "Address"), ("KgPositions", "GeoPosition"), ("KgAccessPoints", "AccessPoint") })
                migrationBuilder.Sql($"""
                    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_{table}_TypedPayload ON dbo.{table} AFTER INSERT, UPDATE AS
                    BEGIN
                        SET NOCOUNT ON;
                        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
                        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''{type}'')
                            THROW 51004, ''KG value payload type does not match entity.'', 1;
                    END');
                    """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS dbo.TR_KgAssertions_CoreContract");
            foreach (var table in new[] { "KgPlaces", "KgBusinessBranches", "KgNames", "KgAddresses", "KgPositions", "KgAccessPoints" })
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS dbo.TR_{table}_TypedPayload");

        }
    }
}
