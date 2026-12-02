DECLARE @HostId INT;
SELECT TOP 1 @HostId = UserId FROM Users WHERE IsHost = 1;
IF @HostId IS NULL
BEGIN
    INSERT INTO Users (Username, Email, PasswordHash, IsHost, CreatedAt) VALUES ('HostUser1', 'host1@test.com', 'dummyhash', 1, GETDATE());
    SET @HostId = SCOPE_IDENTITY();
END

INSERT INTO Properties (HostId, Name, Description, Address, Latitude, Longitude, PricePerNight, Amenities, CreatedAt)
VALUES 
(@HostId, N'Khách sạn Mường Thanh', N'Khách sạn 5 sao sang trọng', N'123 Đường Bờ Biển, Đà Nẵng', 16.0594, 108.2166, 1200000, N'Wifi, Pool, Gym, Spa', GETDATE()),
(@HostId, N'Villa Hội An', N'Villa yên tĩnh phong cách cổ điển', N'45 Phố Cổ, Hội An', 15.8794, 108.3266, 2500000, N'Wifi, Pool, Breakfast', GETDATE()),
(@HostId, N'Homestay Đà Lạt', N'View đồi núi cực đẹp', N'78 Phường 3, Đà Lạt', 11.9404, 108.4383, 500000, N'Wifi, BBQ, Kitchen', GETDATE()),
(@HostId, N'Vinpearl Resort', N'Khu nghỉ dưỡng cao cấp', N'Đảo Hòn Tre, Nha Trang', 12.2155, 109.2435, 3500000, N'Pool, Beach, Buffet', GETDATE()),
(@HostId, N'Saigon Hotel', N'Khách sạn trung tâm tiện lợi', N'Quận 1, TP HCM', 10.7769, 106.7009, 800000, N'Wifi, Breakfast', GETDATE());

SELECT 'Inserted 5 hotels successfully.' AS Result;
