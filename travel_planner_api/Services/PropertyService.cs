using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public class PropertyService : IPropertyService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly string _webRoot;

        public PropertyService(TravelPlannerDbContext context, Microsoft.AspNetCore.Hosting.IWebHostEnvironment? environment = null)
        {
            _context = context;
            _webRoot = environment?.WebRootPath ?? Path.Combine(environment?.ContentRootPath ?? Directory.GetCurrentDirectory(), "wwwroot");
        }

        public async Task<IEnumerable<Property>> GetPropertiesAsync(string? search, decimal? maxPrice, int? guests, int? rooms, DateTime? checkIn, DateTime? checkOut)
        {
            var query = _context.Properties.Include(p => p.PropertyImages).AsQueryable();

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(p => p.Name.Contains(search) || p.Address.Contains(search));
            }

            if (maxPrice.HasValue)
            {
                query = query.Where(p => p.PricePerNight <= maxPrice.Value);
            }

            if (guests.HasValue)
            {
                query = query.Where(p => p.MaxGuests >= guests.Value);
            }

            var properties = await query.ToListAsync();

            var bookedDict = new Dictionary<int, int>();
            if (checkIn.HasValue && checkOut.HasValue)
            {
                var propertyIds = properties.Select(p => p.PropertyId).ToList();
                
                var bookings = await _context.AccommodationBookings
                    .Where(b => propertyIds.Contains(b.PropertyId) && b.Status != "Cancelled")
                    .Where(b => b.CheckInDate < checkOut.Value && b.CheckOutDate > checkIn.Value)
                    .ToListAsync();
                    
                foreach (var b in bookings)
                {
                    if (!bookedDict.ContainsKey(b.PropertyId)) bookedDict[b.PropertyId] = 0;
                    bookedDict[b.PropertyId]++;
                }
            }

            foreach (var p in properties)
            {
                int booked = bookedDict.ContainsKey(p.PropertyId) ? bookedDict[p.PropertyId] : 0;
                p.AvailableRooms = p.TotalRooms - booked;
                if (p.AvailableRooms < 0) p.AvailableRooms = 0;
            }

            if (rooms.HasValue)
            {
                properties = properties.Where(p => p.AvailableRooms >= rooms.Value).ToList();
            }

            return properties;
        }

        public async Task<Property?> GetPropertyAsync(int id)
        {
            return await _context.Properties
                .Include(p => p.PropertyImages)
                .Include(p => p.Host)
                .FirstOrDefaultAsync(p => p.PropertyId == id);
        }

        public async Task<Property> CreatePropertyAsync(CreatePropertyDto dto, int hostId)
        {
            var user = await _context.Users.FindAsync(hostId);
            if (user == null || !user.IsHost)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.UserIsNotHost);
            }

            await using var images = await SafeImageUpload.Prepare(dto.Images);
            var urls = await images.Write(_webRoot, "properties");

            var property = new Property
            {
                HostId = hostId,
                Name = dto.Name,
                Description = dto.Description,
                Address = dto.Address,
                Latitude = dto.Latitude ?? 0,
                Longitude = dto.Longitude ?? 0,
                PricePerNight = dto.PricePerNight,
                PropertyType = dto.PropertyType,
                MaxGuests = dto.MaxGuests,
                Bedrooms = dto.Bedrooms,
                Beds = dto.Beds,
                TotalRooms = dto.TotalRooms,
                Bathrooms = dto.Bathrooms,
                Area = dto.Area,
                CheckInTime = dto.CheckInTime,
                CheckOutTime = dto.CheckOutTime,
                Amenities = dto.Amenities,
                DepositPercentage = dto.DepositPercentage,
                IsFreeCancellation = dto.IsFreeCancellation,
                CreatedAt = System.DateTime.UtcNow
            };

            foreach (var url in urls) property.PropertyImages.Add(new PropertyImage { ImageUrl = url, CreatedAt = DateTime.UtcNow });
            _context.Properties.Add(property);
            await _context.SaveChangesAsync();
            images.Confirm();

            return property;
        }

        public async Task UpdatePropertyAsync(int id, UpdatePropertyDto dto, int hostId)
        {
            var property = await _context.Properties.Include(p => p.PropertyImages).FirstOrDefaultAsync(p => p.PropertyId == id);
            if (property == null)
            {
                throw new KeyNotFoundException();
            }

            if (property.HostId != hostId)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotPropertyHost);
            }

            var deletedIds = dto.DeletedImageIds?.Distinct().ToArray() ?? [];
            var toDelete = property.PropertyImages.Where(i => deletedIds.Contains(i.ImageId)).ToArray();
            if (toDelete.Length != deletedIds.Length) throw new ArgumentException("Có ảnh không thuộc khách sạn này.");
            var remaining = property.PropertyImages.Count - toDelete.Length;
            if ((dto.NewImages?.Count ?? 0) > 0 && remaining + dto.NewImages!.Count > SafeImageUpload.MaxImages)
                throw new UploadLimitException("Khách sạn tối đa 10 ảnh; hãy xóa bớt ảnh trước khi thêm.");
            await using var images = await SafeImageUpload.Prepare(dto.NewImages, Math.Max(0, SafeImageUpload.MaxImages - remaining));
            var urls = await images.Write(_webRoot, "properties");

            property.Name = dto.Name;
            property.Description = dto.Description;
            property.PricePerNight = dto.PricePerNight;
            property.PropertyType = dto.PropertyType;
            property.MaxGuests = dto.MaxGuests;
            property.Bedrooms = dto.Bedrooms;
            property.Beds = dto.Beds;
            property.TotalRooms = dto.TotalRooms;
            property.Bathrooms = dto.Bathrooms;
            property.CheckInTime = dto.CheckInTime;
            property.CheckOutTime = dto.CheckOutTime;
            property.Amenities = dto.Amenities;
            property.DepositPercentage = dto.DepositPercentage;
            property.IsFreeCancellation = dto.IsFreeCancellation;

            _context.PropertyImages.RemoveRange(toDelete);
            foreach (var url in urls) property.PropertyImages.Add(new PropertyImage { ImageUrl = url, CreatedAt = DateTime.UtcNow });

            _context.Entry(property).State = EntityState.Modified;
            
            try
            {
                await _context.SaveChangesAsync();
                images.Confirm();
                foreach (var image in toDelete) SafeImageUpload.DeleteOwned(_webRoot, "properties", image.ImageUrl);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!_context.Properties.Any(e => e.PropertyId == id))
                {
                    throw new KeyNotFoundException();
                }
                else
                {
                    throw;
                }
            }
        }

        public async Task<bool> TogglePropertyStatusAsync(int id, int hostId)
        {
            var property = await _context.Properties.FindAsync(id);
            if (property == null)
            {
                throw new KeyNotFoundException();
            }

            if (property.HostId != hostId)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotPropertyHost);
            }

            property.IsActive = !property.IsActive;
            await _context.SaveChangesAsync();

            return property.IsActive;
        }

        public async Task<IEnumerable<Property>> GetHostPropertiesAsync(int hostId)
        {
            return await _context.Properties
                .Where(p => p.HostId == hostId)
                .Include(p => p.PropertyImages)
                .ToListAsync();
        }
    }
}
