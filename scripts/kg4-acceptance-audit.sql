-- Read-only inventory. Counts are observations, not a replacement for KG eligibility services.
SET NOCOUNT ON;
SELECT SYSUTCDATETIME() AS AuditedAtUtc;
SELECT Status, IsActive, COUNT(*) AS Entries FROM dbo.LocationCatalogEntries GROUP BY Status, IsActive;
SELECT Version FROM dbo.KgContractVersions ORDER BY Version;
SELECT a.PredicateCode,a.ReviewState,a.EvidenceStatus,e.Visibility,
       COUNT(*) AS CurrentAssertions,
       SUM(CASE WHEN a.ValidFrom IS NOT NULL AND a.ValidTo IS NOT NULL THEN 1 ELSE 0 END) AS BoundedAssertions
FROM dbo.KgAssertions a LEFT JOIN dbo.KgEntities e ON e.Id=a.ObjectId
WHERE a.RecordedTo IS NULL AND a.PredicateCode IN
 ('HAS_OPENING_SCHEDULE','HAS_ADMISSION_POLICY','HAS_OPERATIONAL_STATUS','PRICED_BY','HAS_ACCESS_POINT')
GROUP BY a.PredicateCode,a.ReviewState,a.EvidenceStatus,e.Visibility
ORDER BY a.PredicateCode,a.ReviewState,e.Visibility;
SELECT r.Kind,COUNT(*) AS DocumentVersions FROM dbo.KgDocumentVersions d
JOIN dbo.KgImportRuns r ON r.Id=d.ImportRunId
WHERE r.Kind IN ('operating_proposal','pricing_proposal','access_proposal') GROUP BY r.Kind;
SELECT c.Id AS CatalogId,l.Name,e.Visibility,
 (SELECT COUNT(*) FROM dbo.KgAssertions a WHERE a.SubjectId=b.EntityId AND a.RecordedTo IS NULL
    AND a.PredicateCode='HAS_OPENING_SCHEDULE' AND a.ReviewState='validated' AND a.EvidenceStatus='supported'
    AND JSON_VALUE(a.ContextJson,'$.referenceOnly')='true') AS ReviewedReferenceAssertions
FROM dbo.LocationCatalogEntries c JOIN dbo.Locations l ON l.LocationId=c.LocationId
LEFT JOIN dbo.KgLegacyBindings b ON b.LegacyId=c.Id AND b.LegacyTable='LocationCatalogEntries'
LEFT JOIN dbo.KgEntities e ON e.Id=b.EntityId
WHERE c.Id IN (1,5,6,7,9,15) ORDER BY c.Id;
SELECT CAST(JSON_VALUE(d.ContentJson,'$.entityId') AS varchar(36)) AS EntityId,
 CAST(JSON_VALUE(d.ContentJson,'$.serviceScope') AS varchar(40)) AS ServiceScope,
 CAST(JSON_VALUE(d.ContentJson,'$.sourceCheckedAt') AS varchar(45)) AS SourceCheckedAt,
 CAST(JSON_VALUE(d.ContentJson,'$.sourceUrl') AS nvarchar(250)) AS SourceUrl
FROM dbo.KgDocumentVersions d JOIN dbo.KgImportRuns r ON r.Id=d.ImportRunId
WHERE r.Kind='operating_proposal' AND JSON_VALUE(d.ContentJson,'$.serviceScope')='reference_visiting'
ORDER BY EntityId,SourceUrl;
