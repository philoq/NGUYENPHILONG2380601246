-- Additive and idempotent. Back up the selected database before running.
-- Does not update Locations, trip tables, users or EF migration history.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL THROW 50000, 'Locations table is missing; select the correct database.', 1;
IF OBJECT_ID(N'dbo.LocationCatalogEntries', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LocationCatalogEntries (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LocationCatalogEntries PRIMARY KEY,
        LocationId int NOT NULL,
        SeedKey nvarchar(100) NULL,
        City nvarchar(100) NOT NULL,
        CityKey nvarchar(100) NOT NULL,
        Kind nvarchar(30) NOT NULL,
        Area nvarchar(200) NOT NULL,
        SuggestedMinutes int NULL,
        HouseNumber nvarchar(40) NULL,
        Street nvarchar(200) NULL,
        SearchText nvarchar(4000) NOT NULL,
        NormalizedName nvarchar(255) NOT NULL,
        Status nvarchar(20) NOT NULL CONSTRAINT DF_LocationCatalogEntries_Status DEFAULT N'pending',
        IsActive bit NOT NULL CONSTRAINT DF_LocationCatalogEntries_IsActive DEFAULT 1,
        SourceUrl nvarchar(1000) NOT NULL,
        VerificationScope nvarchar(40) NOT NULL,
        SourceReviewedOn date NULL,
        CoordinateStatus nvarchar(20) NOT NULL,
        AccessLatitude float NULL,
        AccessLongitude float NULL,
        AccessSourceUrl nvarchar(1000) NULL,
        AccessReviewedOn date NULL,
        AccessVehicle nvarchar(20) NULL,
        ApprovedBy int NULL,
        ApprovedAt datetime2 NULL,
        UpdatedAt datetime2 NOT NULL,
        Revision nvarchar(32) NOT NULL,
        CONSTRAINT FK_LocationCatalogEntries_Locations FOREIGN KEY (LocationId) REFERENCES dbo.Locations(LocationId),
        CONSTRAINT CK_LocationCatalogEntries_Status CHECK (Status IN (N'pending', N'approved', N'rejected', N'archived'))
    );
    CREATE UNIQUE INDEX IX_LocationCatalogEntries_LocationId ON dbo.LocationCatalogEntries(LocationId);
    CREATE UNIQUE INDEX IX_LocationCatalogEntries_SeedKey ON dbo.LocationCatalogEntries(SeedKey) WHERE SeedKey IS NOT NULL;
    CREATE INDEX IX_LocationCatalogEntries_CityKey_Status_IsActive ON dbo.LocationCatalogEntries(CityKey, Status, IsActive);
    CREATE INDEX IX_LocationCatalogEntries_NormalizedName ON dbo.LocationCatalogEntries(NormalizedName);
END;
IF OBJECT_ID(N'dbo.LocationCatalogAliases', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LocationCatalogAliases (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LocationCatalogAliases PRIMARY KEY,
        EntryId int NOT NULL,
        Name nvarchar(255) NOT NULL,
        NormalizedName nvarchar(255) NOT NULL,
        CONSTRAINT FK_LocationCatalogAliases_Entries FOREIGN KEY (EntryId) REFERENCES dbo.LocationCatalogEntries(Id) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX IX_LocationCatalogAliases_EntryId_NormalizedName ON dbo.LocationCatalogAliases(EntryId, NormalizedName);
END;
IF OBJECT_ID(N'dbo.LocationCatalogProposals', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LocationCatalogProposals (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LocationCatalogProposals PRIMARY KEY,
        SubmittedBy int NOT NULL,
        EntryId int NULL,
        Payload nvarchar(max) NOT NULL,
        Status nvarchar(20) NOT NULL,
        CreatedAt datetime2 NOT NULL,
        ReviewedBy int NULL,
        ReviewedAt datetime2 NULL,
        ReviewNote nvarchar(1000) NULL
    );
    CREATE INDEX IX_LocationCatalogProposals_Status_CreatedAt ON dbo.LocationCatalogProposals(Status, CreatedAt);
END;
IF OBJECT_ID(N'dbo.LocationCatalogAudits', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LocationCatalogAudits (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LocationCatalogAudits PRIMARY KEY,
        EntryId int NULL,
        ActorId int NOT NULL,
        Action nvarchar(40) NOT NULL,
        [Before] nvarchar(max) NULL,
        [After] nvarchar(max) NULL,
        CreatedAt datetime2 NOT NULL
    );
    CREATE INDEX IX_LocationCatalogAudits_EntryId_CreatedAt ON dbo.LocationCatalogAudits(EntryId, CreatedAt);
END;
COMMIT TRANSACTION;
