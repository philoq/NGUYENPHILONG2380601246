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
    public class ItineraryDayService : IItineraryDayService
    {
        private readonly TravelPlannerDbContext _context;

        public ItineraryDayService(TravelPlannerDbContext context)
        {
            _context = context;
        }

        private async Task<bool> CanEditItinerary(int itineraryId, int currentUserId)
        {
            var itinerary = await _context.Itineraries.FindAsync(itineraryId);
            if (itinerary == null) return false;

            if (itinerary.OwnerId == currentUserId) return true;

            var member = await _context.ItineraryMembers
                .FirstOrDefaultAsync(m => m.ItineraryId == itineraryId && m.UserId == currentUserId && m.Status == "Accepted");
                
            if (member != null && (member.Role == "Deputy" || member.Role == "Admin")) return true;

            return false;
        }

        public async Task<IEnumerable<ItineraryDay>> GetItineraryDaysAsync(int currentUserId)
        {
            return await ReadableDays(currentUserId).AsNoTracking().ToListAsync();
        }

        public async Task<ItineraryDay?> GetItineraryDayAsync(int id, int currentUserId)
        {
            return await ReadableDays(currentUserId).AsNoTracking().FirstOrDefaultAsync(d => d.DayId == id);
        }

        public async Task<IEnumerable<ItineraryDay>?> GetDaysByItineraryAsync(int itineraryId, int currentUserId)
        {
            var days = await ReadableDays(currentUserId).AsNoTracking()
                .Where(d => d.ItineraryId == itineraryId)
                .OrderBy(d => d.DayNumber)
                .ToListAsync();

            if (days == null || !days.Any())
            {
                return null;
            }

            return days;
        }

        private IQueryable<ItineraryDay> ReadableDays(int userId)
        {
            var tripIds = _context.Itineraries.Readable(userId).Select(i => i.ItineraryId);
            return _context.ItineraryDays.Where(d => tripIds.Contains(d.ItineraryId));
        }

        public async Task<object> PostItineraryDayAsync(CreateDayRequest request, int currentUserId)
        {
            var itineraryExists = await _context.Itineraries.AnyAsync(i => i.ItineraryId == request.ItineraryId);
            if (!itineraryExists) throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryNotFoundEx);

            if (!await CanEditItinerary(request.ItineraryId, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToAddDay);

            var targetDate = DateOnly.FromDateTime(request.Date);

            bool isExist = await _context.ItineraryDays
                .AnyAsync(d => d.ItineraryId == request.ItineraryId && d.Date == targetDate);

            if (isExist)
            {
                throw new InvalidOperationException(AppConstants.ErrorMessages.DayAlreadyExists);
            }

            var newDay = new ItineraryDay
            {
                ItineraryId = request.ItineraryId,
                DayNumber = 0,
                Date = targetDate
            };

            _context.ItineraryDays.Add(newDay);
            await _context.SaveChangesAsync();

            var allDaysInItinerary = await _context.ItineraryDays
                .Where(d => d.ItineraryId == request.ItineraryId)
                .OrderBy(d => d.Date)
                .ToListAsync();

            int currentIndex = 1;
            foreach (var day in allDaysInItinerary)
            {
                day.DayNumber = currentIndex;
                currentIndex++;
            }

            _context.ItineraryDays.UpdateRange(allDaysInItinerary);
            await _context.SaveChangesAsync();

            return new
            {
                message = "Thêm ngày và sắp xếp lại thành công!",
                dayId = newDay.DayId,
                data = allDaysInItinerary
            };
        }

        public async Task<object> GenerateDaysAsync(GenerateDaysRequest request, int currentUserId)
        {
            if (request.NumberOfDays <= 0 || request.NumberOfDays > 30)
            {
                throw new ArgumentException(AppConstants.ErrorMessages.InvalidNumberOfDays);
            }

            var itineraryExists = await _context.Itineraries.AnyAsync(i => i.ItineraryId == request.ItineraryId);
            if (!itineraryExists) throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryNotFoundEx);

            if (!await CanEditItinerary(request.ItineraryId, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToAddDay);

            var daysToAdd = new List<ItineraryDay>();
            for (int i = 1; i <= request.NumberOfDays; i++)
            {
                daysToAdd.Add(new ItineraryDay
                {
                    ItineraryId = request.ItineraryId,
                    DayNumber = i,
                    Date = DateOnly.FromDateTime(request.StartDate.AddDays(i - 1))
                });
            }

            _context.ItineraryDays.AddRange(daysToAdd);
            await _context.SaveChangesAsync();

            return new { message = $"Đã tạo thành công {request.NumberOfDays} ngày!" };
        }

        public async Task<object> PutItineraryDayAsync(int id, UpdateDayRequest request, int currentUserId)
        {
            var day = await _context.ItineraryDays.FindAsync(id);
            if (day == null) throw new KeyNotFoundException();

            if (!await CanEditItinerary(day.ItineraryId, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToEditDay);

            var targetDate = DateOnly.FromDateTime(request.StartDate);

            if (day.Date != targetDate)
            {
                bool isExist = await _context.ItineraryDays
                    .AnyAsync(d => d.ItineraryId == day.ItineraryId && d.Date == targetDate && d.DayId != id);

                if (isExist)
                {
                    throw new InvalidOperationException(AppConstants.ErrorMessages.DayAlreadyExists);
                }
            }

            day.Date = targetDate;
            _context.Entry(day).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            var allDaysInItinerary = await _context.ItineraryDays
                .Where(d => d.ItineraryId == day.ItineraryId)
                .OrderBy(d => d.Date)
                .ToListAsync();

            int currentIndex = 1;
            foreach (var d in allDaysInItinerary)
            {
                d.DayNumber = currentIndex;
                currentIndex++;
            }

            _context.ItineraryDays.UpdateRange(allDaysInItinerary);
            await _context.SaveChangesAsync();

            return new
            {
                message = "Cập nhật ngày thành công!",
                data = allDaysInItinerary
            };
        }

        public async Task DeleteItineraryDayAsync(int id, int currentUserId)
        {
            var itineraryDay = await _context.ItineraryDays.FindAsync(id);
            if (itineraryDay == null) throw new KeyNotFoundException();

            if (!await CanEditItinerary(itineraryDay.ItineraryId, currentUserId)) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToDeleteDay);

            var relatedDestinations = _context.ItineraryDestinations.Where(d => d.DayId == id);
            _context.ItineraryDestinations.RemoveRange(relatedDestinations);

            _context.ItineraryDays.Remove(itineraryDay);
            await _context.SaveChangesAsync();
        }
    }
}
