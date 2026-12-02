using Microsoft.EntityFrameworkCore.Migrations;

namespace TravelPlannerAPI.KnowledgeGraph.Migrations;

public partial class KgOperationalContracts
{
    private static void AddOperationalGuards(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AssertionGuard(true));
        foreach (var (table, type) in new[] {
            ("KgOpeningSchedules", "OpeningSchedule"), ("KgScheduleExceptions", "ScheduleException"),
            ("KgAdmissionPolicies", "AdmissionPolicy"), ("KgPriceOffers", "PriceOffer"),
            ("KgEligibilityRules", "EligibilityRule"), ("KgOperationalStatuses", "OperationalStatusObservation"),
            ("KgTravelModes", "TravelMode"), ("KgRouteEstimates", "RouteEstimate") })
            migrationBuilder.Sql($"""
                EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_{table}_TypedPayload ON dbo.{table} AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG operational payloads are immutable.'', 1;
                    IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id=i.EntityId
                               WHERE e.TypeCode<>''{type}'' OR e.ContractVersion<>''1.1.0'')
                        THROW 51004, ''KG operational payload does not match entity/version.'', 1;
                END');
                """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgOpeningWindows_Immutable ON dbo.KgOpeningWindows AFTER INSERT, UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG opening windows are immutable.'', 1;
                DECLARE @owners TABLE (Id uniqueidentifier PRIMARY KEY);
                INSERT @owners SELECT DISTINCT e.Id FROM dbo.KgEntities e WITH (UPDLOCK,HOLDLOCK)
                    JOIN inserted i ON i.OwnerEntityId=e.Id;
                IF EXISTS (SELECT 1 FROM inserted i
                    LEFT JOIN dbo.KgOpeningSchedules s ON s.EntityId=i.OwnerEntityId
                    LEFT JOIN dbo.KgScheduleExceptions x ON x.EntityId=i.OwnerEntityId
                    WHERE NOT (s.EntityId IS NOT NULL AND s.Pattern=''weekly'' AND i.Weekday IS NOT NULL
                               OR x.EntityId IS NOT NULL AND x.ExceptionKind=''custom'' AND i.Weekday IS NULL))
                    THROW 51004, ''Opening window owner or weekday invalid.'', 1;
                IF EXISTS (SELECT 1 FROM inserted i
                    LEFT JOIN dbo.KgOpeningSchedules s ON s.EntityId=i.OwnerEntityId
                    LEFT JOIN dbo.KgScheduleExceptions x ON x.EntityId=i.OwnerEntityId
                    WHERE (SELECT COUNT(*) FROM dbo.KgOpeningWindows w WHERE w.OwnerEntityId=i.OwnerEntityId)>COALESCE(s.WindowCount,x.WindowCount,0))
                    THROW 51003, ''Opening window set is sealed; create a new schedule version.'', 1;
                IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgOpeningWindows w ON w.OwnerEntityId=i.OwnerEntityId AND w.Id<>i.Id
                    WHERE (ISNULL(i.Weekday,0)*1440+i.StartMinute < ISNULL(w.Weekday,0)*1440+w.EndMinute AND
                           ISNULL(w.Weekday,0)*1440+w.StartMinute < ISNULL(i.Weekday,0)*1440+i.EndMinute)
                       OR (i.Weekday=6 AND w.Weekday=0 AND 8640+i.EndMinute>10080+w.StartMinute)
                       OR (w.Weekday=6 AND i.Weekday=0 AND 8640+w.EndMinute>10080+i.StartMinute))
                    THROW 51004, ''Opening windows overlap.'', 1;
            END');
            """);
    }

    private static string AssertionGuard(bool compatible) => $$"""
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
            IF EXISTS (SELECT 1 FROM deleted d JOIN inserted i ON i.Id=d.Id
                WHERE d.RecordedTo IS NOT NULL AND (i.RecordedTo IS NULL OR i.RecordedTo<>d.RecordedTo))
                THROW 51005, ''KG closed history cannot be reopened or rewritten.'', 1;
            IF EXISTS (
                SELECT 1 FROM inserted i JOIN dbo.KgEntities s ON s.Id=i.SubjectId
                JOIN dbo.KgPredicateDefinitions p ON p.Code=i.PredicateCode AND p.ContractVersion=i.ContractVersion
                LEFT JOIN dbo.KgEntities o ON o.Id=i.ObjectId
                WHERE p.IsImplemented=0 OR s.Visibility=''private'' OR o.Visibility=''private''
                   OR {{(compatible ? "NOT (s.ContractVersion=i.ContractVersion OR i.ContractVersion=''1.1.0'' AND s.ContractVersion=''1.0.0'') OR (o.Id IS NOT NULL AND NOT (o.ContractVersion=i.ContractVersion OR i.ContractVersion=''1.1.0'' AND o.ContractVersion=''1.0.0''))" : "s.ContractVersion<>i.ContractVersion OR (o.Id IS NOT NULL AND o.ContractVersion<>i.ContractVersion)")}}
                   OR NOT EXISTS (SELECT 1 FROM OPENJSON(p.DomainJson) d WHERE d.value=s.TypeCode)
                   OR (i.ObjectId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM OPENJSON(p.RangeJson) r WHERE r.value=o.TypeCode))
                   OR ISNULL(i.ScalarType,''entity'')<>p.ValueKind OR ISNULL(i.UnitCode,'''')<>ISNULL(p.UnitCode,'''')
                   OR LEFT(LTRIM(i.ContextJson),1)<>''{''
                   OR EXISTS (SELECT 1 FROM OPENJSON(p.ContextKeysJson) c WHERE NULLIF(JSON_VALUE(i.ContextJson,''$.''+c.value),'''') IS NULL)
                   OR (i.PredicateCode IN (''PLANNING_AREA_LABEL'',''SUGGESTED_VISIT_MINUTES'') AND i.KnowledgeClass<>''planning_assumption'')
                   OR (i.PredicateCode=''SUGGESTED_VISIT_MINUTES'' AND i.ScalarInteger NOT BETWEEN 5 AND 720)
            ) THROW 51002, ''KG predicate domain/range, context, unit or version is invalid.'', 1;
        END');
        """;
}
