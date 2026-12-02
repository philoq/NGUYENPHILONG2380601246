using Microsoft.EntityFrameworkCore.Migrations;

namespace TravelPlannerAPI.KnowledgeGraph.Migrations;

public partial class KgPricingTerms
{
    private static void RemovePricingGuards(MigrationBuilder m)
    {
        m.Sql("IF EXISTS (SELECT 1 FROM dbo.KgContractVersions WHERE Version='1.2.0') OR EXISTS (SELECT 1 FROM dbo.KgPriceTerms) THROW 51003, 'Pricing contract in use; restore a reviewed backup instead of deleting history.', 1;");
        m.Sql("DROP TRIGGER IF EXISTS dbo.TR_KgAssertions_PricingScope;");
        m.Sql(PricingAssertionGuard().Replace(" OR i.ContractVersion=''1.2.0'' AND s.ContractVersion IN (''1.0.0'',''1.1.0'')", "")
            .Replace(" OR i.ContractVersion=''1.2.0'' AND o.ContractVersion IN (''1.0.0'',''1.1.0'')", ""));
        foreach(var (table,type) in new[]{("KgPriceOffers","PriceOffer"),("KgEligibilityRules","EligibilityRule")})
            m.Sql($"""
                EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_{table}_TypedPayload ON dbo.{table} AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG operational payloads are immutable.'', 1;
                    IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id=i.EntityId WHERE e.TypeCode<>''{type}'' OR e.ContractVersion<>''1.1.0'')
                        THROW 51004, ''KG operational payload type/version invalid.'', 1;
                END');
                """);
    }
    private static void AddPricingGuards(MigrationBuilder m)
    {
        m.Sql(PricingAssertionGuard());
        foreach(var (table,type) in new[]{("KgPriceOffers","PriceOffer"),("KgEligibilityRules","EligibilityRule")})
            m.Sql($"""
                EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_{table}_TypedPayload ON dbo.{table} AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG pricing payloads are immutable.'', 1;
                    IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id=i.EntityId
                        WHERE e.TypeCode<>''{type}'' OR e.ContractVersion NOT IN (''1.1.0'',''1.2.0''))
                        THROW 51004, ''KG pricing payload version/type mismatch.'', 1;
                END');
                """);
        m.Sql("""
            EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgPriceTerms_Immutable ON dbo.KgPriceTerms AFTER INSERT, UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG price terms are immutable.'', 1;
                IF EXISTS (SELECT 1 FROM inserted WHERE LEN(ItemKey)<=8 OR LEFT(ItemKey,8) COLLATE Latin1_General_100_BIN2 NOT IN (''service:'',''package:''))
                    THROW 51004, ''Price key must declare atomic service or flat package.'', 1;
                IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id=i.EntityId
                    JOIN dbo.KgEntities s ON s.Id=i.ScopeEntityId JOIN dbo.KgPriceOffers p ON p.EntityId=i.EntityId
                    WHERE e.ContractVersion<>''1.2.0'' OR e.TypeCode<>''PriceOffer'' OR s.TypeCode NOT IN (''Place'',''BusinessBranch'') OR
                    (i.QuantityBasis<>''unknown'' AND i.QuantityBasis<>CASE p.ChargeUnit WHEN ''per_person'' THEN ''person'' WHEN ''per_group'' THEN ''group'' WHEN ''per_room_per_night'' THEN ''room_night'' WHEN ''per_vehicle'' THEN ''vehicle'' WHEN ''per_trip'' THEN ''trip'' END))
                    THROW 51004, ''KG price terms scope/version/unit invalid.'', 1;
            END');
            """);
        m.Sql("""
            EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgPriceComponents_Immutable ON dbo.KgPriceComponents AFTER INSERT, UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG price components are immutable.'', 1;
                DECLARE @owners TABLE (Id uniqueidentifier PRIMARY KEY);
                INSERT @owners SELECT DISTINCT t.EntityId FROM dbo.KgPriceTerms t WITH (UPDLOCK,HOLDLOCK) JOIN inserted i ON i.PriceEntityId=t.EntityId;
                IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgPriceTerms t ON t.EntityId=i.PriceEntityId
                    WHERE i.ComponentKey=t.ItemKey OR LEFT(i.ComponentKey,8) COLLATE Latin1_General_100_BIN2<>''service:'' OR LEN(i.ComponentKey)<=8 OR
                    (LEFT(t.ItemKey,8)=''service:'' AND i.Role=''included'') OR
                    (SELECT COUNT(*) FROM dbo.KgPriceComponents c WHERE c.PriceEntityId=t.EntityId)>t.ComponentCount)
                    THROW 51004, ''KG component set sealed or self reference.'', 1;
            END');
            """);
        m.Sql("""
            EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgAssertions_PricingScope ON dbo.KgAssertions AFTER INSERT AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgPriceTerms t ON t.EntityId=i.ObjectId
                    WHERE i.PredicateCode=''PRICED_BY'' AND t.ScopeEntityId<>i.SubjectId)
                    THROW 51004, ''Price belongs to another service scope.'', 1;
                IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgPriceTerms t ON t.EntityId=i.SubjectId
                    WHERE i.PredicateCode=''HAS_ELIGIBILITY'' AND (t.EligibilityState<>''rules'' OR
                    (SELECT COUNT(*) FROM dbo.KgAssertions a WHERE a.SubjectId=t.EntityId AND a.PredicateCode=''HAS_ELIGIBILITY'' AND a.RecordedTo IS NULL)>t.EligibilityCount))
                    THROW 51004, ''Price eligibility set is sealed.'', 1;
            END');
            """);
    }
    private static string PricingAssertionGuard() => $$"""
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
                   OR NOT (s.ContractVersion=i.ContractVersion OR i.ContractVersion=''1.1.0'' AND s.ContractVersion=''1.0.0'' OR i.ContractVersion=''1.2.0'' AND s.ContractVersion IN (''1.0.0'',''1.1.0'')) OR (o.Id IS NOT NULL AND NOT (o.ContractVersion=i.ContractVersion OR i.ContractVersion=''1.1.0'' AND o.ContractVersion=''1.0.0'' OR i.ContractVersion=''1.2.0'' AND o.ContractVersion IN (''1.0.0'',''1.1.0'')))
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

