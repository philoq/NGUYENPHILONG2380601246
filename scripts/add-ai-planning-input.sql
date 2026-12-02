-- Additive deployment for an existing local database; does not modify trips or KG facts.
SET XACT_ABORT ON;
IF DB_NAME() <> N'TravelPlannerDB' THROW 50000, 'Unexpected database', 1;
IF OBJECT_ID(N'dbo.Itineraries', N'U') IS NULL THROW 50000, 'Missing Itineraries table', 1;
IF COL_LENGTH(N'dbo.Itineraries', N'AiPlanningInputJson') IS NULL
    ALTER TABLE dbo.Itineraries ADD AiPlanningInputJson nvarchar(max) NULL;
