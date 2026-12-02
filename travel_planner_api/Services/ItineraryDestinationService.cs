using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public class ItineraryDestinationService : IItineraryDestinationService
    {
        private readonly TravelPlannerDbContext _context;

        public ItineraryDestinationService(TravelPlannerDbContext context)
        {
            _context = context;
        }

        private async Task<bool> CanEditItinerary(int itineraryId, int currentUserId)
        {
            var itinerary = await _context.Itineraries.AsNoTracking().SingleOrDefaultAsync(i => i.ItineraryId == itineraryId);
            if (itinerary == null) return false;

            if (itinerary.OwnerId == currentUserId) return true;

            var member = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == currentUserId && m.Status == "Accepted");
                
            if (member != null && (member.Role == "Deputy" || member.Role == "Admin")) return true;

            return false;
        }

        public async Task<IEnumerable<ItineraryDestination>> GetItineraryDestinationsAsync(int currentUserId)
        {
            return await ReadableDestinations(currentUserId).AsNoTracking().ToListAsync();
        }

        public async Task<ItineraryDestination?> GetItineraryDestinationAsync(int id, int currentUserId)
        {
            return await ReadableDestinations(currentUserId).AsNoTracking().FirstOrDefaultAsync(d => d.DestinationId == id);
        }

        public async Task<IEnumerable<ItineraryDestination>?> GetDestinationsByDayAsync(int dayId, int currentUserId)
        {
            var destinations = await ReadableDestinations(currentUserId).AsNoTracking()
                .Include(d => d.Location)
                .Where(d => d.DayId == dayId)
                .OrderBy(d => d.VisitOrder)
                .ToListAsync();

            if (destinations == null || !destinations.Any())
            {
                return null;
            }

            return destinations;
        }

        private IQueryable<ItineraryDestination> ReadableDestinations(int userId)
        {
            var tripIds = _context.Itineraries.Readable(userId).Select(i => i.ItineraryId);
            var dayIds = _context.ItineraryDays.Where(d => tripIds.Contains(d.ItineraryId)).Select(d => d.DayId);
            return _context.ItineraryDestinations.Where(d => dayIds.Contains(d.DayId));
        }

        public async Task<ActivityMutationResult> PutItineraryDestinationAsync(int id, UpdateDestinationRequest request, int currentUserId)
        {
            var tripId = await _context.ItineraryDestinations.AsNoTracking().Where(d => d.DestinationId == id)
                .Select(d => (int?)d.Day!.ItineraryId).SingleOrDefaultAsync();
            if (!tripId.HasValue) throw new KeyNotFoundException(AppConstants.ErrorMessages.LocationNotFound);
            return await TripScheduleWrite.Run(_context, tripId.Value, async () => {
                if (!await CanEditItinerary(tripId.Value, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToEditLocation);
                ValidatePlace(request.LocationName, request.Address, request.Latitude, request.Longitude);
                var time = ActivityScheduleGuard.ParseTime(request.ExpectedArrivalTime);
                var dest = await _context.ItineraryDestinations.Include(d => d.Day).Include(d => d.Location).SingleAsync(d => d.DestinationId == id);
                // Refresh preloaded entities after acquiring the cross-request lock.
                await _context.Entry(dest).ReloadAsync();
                dest.Location = await _context.Locations.SingleAsync(l => l.LocationId == dest.LocationId);
                await _context.Entry(dest.Location).ReloadAsync();
                var (trip, activities) = await Schedule(tripId.Value);
                var day = trip.ItineraryDays.Single(d => d.DayId == dest.DayId);
                var duration = request.DurationMinutes ?? dest.DurationMinutes;
                var selected = await FindCatalogLocation(request.CatalogLocationId);
                var name = selected?.Name ?? request.LocationName;
                var warnings = ActivityScheduleGuard.Check(trip, day, activities, id, name, time, duration, dest.Location?.Name);
                if (dest.ActivityType == "logistics" && ActivityScheduleGuard.IsHotelAppointment(dest.Location?.Name) &&
                    !string.Equals(dest.Location!.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Hoạt động nhận/trả phòng cần giữ tên để đối chiếu mốc giờ. Bạn có thể chỉnh giờ và thời lượng; địa điểm nơi ở được quản lý riêng.");
                var unchanged = dest.Location != null && dest.Location.Name == request.LocationName.Trim() &&
                    (request.Address ?? dest.Location.Address) == dest.Location.Address &&
                    (!request.Latitude.HasValue || request.Latitude == dest.Location.Latitude) &&
                    (!request.Longitude.HasValue || request.Longitude == dest.Location.Longitude);
                dest.Location = selected ?? (unchanged ? dest.Location : await ResolveLocation(request.LocationName.Trim(), request.Address, request.Latitude, request.Longitude));
                dest.ExpectedArrivalTime = time;
                dest.DurationMinutes = duration;
                dest.OpeningHoursStatus = null;
                await InvalidateEstimate(tripId.Value);
                await ReorderForSave(dest.DayId);
                await _context.SaveChangesAsync();
                return new ActivityMutationResult(dest.DestinationId, warnings.Length == 0 ? "checked" : "partial", warnings);
            });
        }

        public async Task<ActivityMutationResult> PostDestinationAsync(CreateDestinationRequest request, int currentUserId)
        {
            var day = await _context.ItineraryDays.AsNoTracking().SingleOrDefaultAsync(d => d.DayId == request.ItineraryDayId);
            if (day == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.DayNotFound);
            return await TripScheduleWrite.Run(_context, day.ItineraryId, async () => {
                if (!await CanEditItinerary(day.ItineraryId, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToAddLocation);
                ValidatePlace(request.LocationName, request.Address, request.Latitude, request.Longitude);
                var time = ActivityScheduleGuard.ParseTime(request.ExpectedArrivalTime);
                var (trip, activities) = await Schedule(day.ItineraryId);
                var currentDay = trip.ItineraryDays.Single(d => d.DayId == request.ItineraryDayId);
                var selected = await FindCatalogLocation(request.CatalogLocationId);
                var warnings = ActivityScheduleGuard.Check(trip, currentDay, activities, null, selected?.Name ?? request.LocationName, time, request.DurationMinutes, null);
                var dest = new ItineraryDestination {
                    DayId = request.ItineraryDayId,
                    Location = selected ?? await ResolveLocation(request.LocationName.Trim(), request.Address, request.Latitude, request.Longitude),
                    ExpectedArrivalTime = time, DurationMinutes = request.DurationMinutes, ActivityType = "visit"
                };
                _context.ItineraryDestinations.Add(dest);
                await InvalidateEstimate(day.ItineraryId);
                await ReorderForSave(dest.DayId, dest);
                await _context.SaveChangesAsync();
                return new ActivityMutationResult(dest.DestinationId, warnings.Length == 0 ? "checked" : "partial", warnings);
            });
        }

        private async Task<(Itinerary Trip, List<ItineraryDestination> Activities)> Schedule(int tripId)
        {
            var trip = await _context.Itineraries.AsNoTracking().Include(t => t.ItineraryDays).SingleAsync(t => t.ItineraryId == tripId);
            var activities = await _context.ItineraryDestinations.AsNoTracking().Include(d => d.Day).Include(d => d.Location)
                .Where(d => d.Day!.ItineraryId == tripId && !d.IsCancelled).ToListAsync();
            return (trip, activities);
        }

        private async Task<Location?> FindCatalogLocation(int? locationId)
        {
            if (!locationId.HasValue) return null;
            return await _context.Locations.SingleOrDefaultAsync(l => l.LocationId == locationId.Value &&
                _context.LocationCatalogEntries.Any(e => e.LocationId == l.LocationId && e.IsActive && e.Status == "approved"))
                ?? throw new ArgumentException("Địa điểm đã chọn không còn trong danh mục đang hoạt động. Vui lòng tìm và chọn lại.");
        }

        private async Task<Location> ResolveLocation(string name, string? address, double? latitude, double? longitude)
        {
            // Reuse exact manual identities only; never mutate a location shared with another trip.
            return await _context.Locations.FirstOrDefaultAsync(l => l.Name == name && l.Address == address && l.Latitude == latitude && l.Longitude == longitude &&
                !_context.LocationCatalogEntries.Any(e => e.LocationId == l.LocationId))
                ?? new Location { Name = name, Address = address, Latitude = latitude, Longitude = longitude };
        }

        private static void ValidatePlace(string? name, string? address, double? latitude, double? longitude)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || address?.Length > 500)
                throw new ArgumentException("Tên địa điểm cần từ 1 đến 200 ký tự; địa chỉ tối đa 500 ký tự.");
            if (latitude.HasValue != longitude.HasValue || latitude.HasValue &&
                (!double.IsFinite(latitude.Value) || !double.IsFinite(longitude!.Value) || Math.Abs(latitude.Value) > 90 || Math.Abs(longitude.Value) > 180))
                throw new ArgumentException("Tọa độ địa điểm không hợp lệ.");
        }

        private async Task ReorderForSave(int dayId, ItineraryDestination? added = null)
        {
            var rows = await _context.ItineraryDestinations.Where(d => d.DayId == dayId).ToListAsync();
            if (added != null) rows.Add(added);
            var ordered = rows.Where(d => _context.Entry(d).State != EntityState.Deleted)
                .OrderBy(d => d.ExpectedArrivalTime).ThenBy(d => d.DestinationId).ToList();
            for (var i = 0; i < ordered.Count; i++) ordered[i].VisitOrder = i + 1;
        }

        private async Task InvalidateEstimate(int tripId)
        {
            var trip = await _context.Itineraries.SingleAsync(t => t.ItineraryId == tripId);
            var context = PlannerPlaceBinding.ReadContext(trip.AiPlanningInputJson);
            if (context?.Estimation == null) return;
            context.Estimation.ScheduleStatus = "outdated";
            trip.AiPlanningInputJson = System.Text.Json.JsonSerializer.Serialize(context);
        }

        public async Task DeleteItineraryDestinationAsync(int id, int currentUserId)
        {
            var tripId = await _context.ItineraryDestinations.AsNoTracking().Where(d => d.DestinationId == id)
                .Select(d => (int?)d.Day!.ItineraryId).SingleOrDefaultAsync();
            if (!tripId.HasValue) throw new KeyNotFoundException(AppConstants.ErrorMessages.LocationNotFoundForDeletion);
            await TripScheduleWrite.Run(_context, tripId.Value, async () => {
                if (!await CanEditItinerary(tripId.Value, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToDeleteLocation);
                var destination = await _context.ItineraryDestinations.SingleAsync(d => d.DestinationId == id);
                _context.ItineraryDestinations.Remove(destination);
                await InvalidateEstimate(tripId.Value);
                await ReorderForSave(destination.DayId);
                await _context.SaveChangesAsync();
                return true;
            });
        }

    }
}
