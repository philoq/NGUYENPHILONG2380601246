SET XACT_ABORT ON;
IF DB_NAME() <> N'TravelPlannerDB' THROW 50000, 'Unexpected database', 1;
IF OBJECT_ID(N'dbo.ItineraryDestinations', N'U') IS NULL THROW 50000, 'Missing destination table', 1;
BEGIN TRANSACTION;
IF COL_LENGTH(N'dbo.ItineraryDestinations', N'DurationMinutes') IS NULL
    ALTER TABLE dbo.ItineraryDestinations ADD DurationMinutes int NULL;
IF COL_LENGTH(N'dbo.ItineraryDestinations', N'ActivityType') IS NULL
    ALTER TABLE dbo.ItineraryDestinations ADD ActivityType nvarchar(32) NULL;
IF COL_LENGTH(N'dbo.ItineraryDestinations', N'OpeningHoursStatus') IS NULL
    ALTER TABLE dbo.ItineraryDestinations ADD OpeningHoursStatus nvarchar(16) NULL;
COMMIT;
