SET XACT_ABORT ON;
IF OBJECT_ID('dbo.KgOpeningHoursDiscovery', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.KgOpeningHoursDiscovery (
        CatalogId int NOT NULL PRIMARY KEY REFERENCES dbo.LocationCatalogEntries(Id) ON DELETE CASCADE,
        Status nvarchar(32) NOT NULL,
        CheckedAt datetimeoffset NULL,
        NextAttemptAt datetimeoffset NOT NULL,
        EvidenceJson nvarchar(max) NULL
    );
END;
