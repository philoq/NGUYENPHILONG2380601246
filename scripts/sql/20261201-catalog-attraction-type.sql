SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.LocationCatalogEntries', 'AttractionType') IS NULL
BEGIN
    ALTER TABLE dbo.LocationCatalogEntries ADD AttractionType nvarchar(32) NULL;

    EXEC sys.sp_executesql N'
        UPDATE e SET AttractionType = s.AttractionType
        FROM dbo.LocationCatalogEntries e
        JOIN dbo.Locations l ON l.LocationId = e.LocationId
        JOIN (VALUES
            (N''Thiền viện Trúc Lâm'', ''religious_site''),
            (N''Bảo tàng Lâm Đồng'', ''museum_palace''),
            (N''Hồ Xuân Hương'', ''public_space''),
            (N''Thác Datanla'', ''managed_attraction'')
        ) s(Name, AttractionType) ON l.Name = s.Name
        WHERE e.CityKey = ''dalat'' AND e.Kind = ''attraction'' AND e.Status = ''approved'';';
END;
COMMIT;
