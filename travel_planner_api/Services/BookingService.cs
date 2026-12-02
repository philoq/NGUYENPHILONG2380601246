using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using Microsoft.AspNetCore.Http;

namespace TravelPlannerAPI.Services
{
    public class BookingService : IBookingService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly IWebHostEnvironment _environment;

        public BookingService(TravelPlannerDbContext context, IWebHostEnvironment environment)
        {
            _context = context;
            _environment = environment;
        }

        public async Task<int> CreateBookingAsync(CreateBookingDto dto, int userId)
        {
            var property = await _context.Properties.FindAsync(dto.PropertyId);
            if (property == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.PropertyNotFound);

            var checkIn = dto.CheckInDate.Date;
            var checkOut = dto.CheckOutDate.Date;
            if (dto.ItineraryId is int tripId)
            {
                (checkIn, checkOut) = await GetTripDates(tripId, userId);
                if (dto.CheckInDate.Date != checkIn || dto.CheckOutDate.Date != checkOut)
                    throw new ArgumentException("Ngày của chuyến đã thay đổi. Vui lòng chọn lại chuyến để cập nhật số đêm và tiền cọc.");
            }

            var days = (checkOut - checkIn).Days;
            if (days <= 0) throw new ArgumentException(AppConstants.ErrorMessages.InvalidDates);

            var booking = new AccommodationBooking
            {
                PropertyId = dto.PropertyId,
                ItineraryId = dto.ItineraryId,
                CheckInDate = checkIn,
                CheckOutDate = checkOut,
                CheckInTime = ParseTime(property.CheckInTime, 14),
                CheckOutTime = ParseTime(property.CheckOutTime, 12),
                CustomerName = dto.CustomerName,
                CustomerPhone = dto.CustomerPhone,
                CustomerEmail = dto.CustomerEmail,
                UserId = userId,
                TotalPrice = property.PricePerNight * (decimal)days,
                Status = "Pending",
                CreatedAt = System.DateTime.UtcNow
            };
            booking.DepositAmount = booking.TotalPrice * property.DepositPercentage / 100;

            _context.AccommodationBookings.Add(booking);
            await _context.SaveChangesAsync();

            return booking.BookingId;
        }

        public async Task<object?> GetBookingAsync(int id, int userId)
        {
            var booking = await _context.AccommodationBookings
                .Include(b => b.Property)
                .FirstOrDefaultAsync(b => b.BookingId == id);

            if (booking == null) return null;
            
            if (booking.UserId != userId && booking.Property!.HostId != userId)
            {
                throw new UnauthorizedAccessException();
            }

            return new
            {
                booking.BookingId,
                booking.PropertyId,
                booking.ItineraryId,
                booking.ItinerarySyncedAt,
                booking.CheckInTime,
                booking.CheckOutTime,
                DemoPaymentAvailable = _environment.IsDevelopment(),
                PropertyName = booking.Property.Name,
                booking.CheckInDate,
                booking.CheckOutDate,
                booking.TotalPrice,
                booking.DepositAmount,
                booking.CustomerName,
                booking.CustomerEmail,
                booking.CustomerPhone,
                booking.Status,
                booking.CreatedAt
            };
        }

        public async Task<IEnumerable<object>> GetMyBookingsAsync(int userId)
        {
            return await _context.AccommodationBookings
                .Include(b => b.Property)
                .Where(b => b.UserId == userId)
                .OrderByDescending(b => b.CreatedAt)
                .Select(b => new {
                    b.BookingId,
                    b.PropertyId,
                    b.ItineraryId,
                    b.ItinerarySyncedAt,
                    PropertyName = b.Property!.Name,
                    PropertyAddress = b.Property.Address,
                    b.CheckInDate,
                    b.CheckOutDate,
                    b.TotalPrice,
                    b.DepositAmount,
                    b.Status,
                    b.CustomerName,
                    b.CustomerPhone,
                    b.CreatedAt
                })
                .ToListAsync();
        }

        // The current VNPay adapter cannot verify a signed payment notification.
        public Task<string> PaymentCallbackAsync(string vnp_TxnRef, string vnp_ResponseCode, string vnp_OrderInfo, IQueryCollection query)
            => Task.FromResult("Failed");

        public async Task ConfirmPaymentAsync(int id, int userId)
        {
            if (!_environment.IsDevelopment()) throw new UnauthorizedAccessException("Chỉ hỗ trợ thanh toán mô phỏng trong môi trường phát triển.");
            var tripId = await _context.AccommodationBookings.AsNoTracking()
                .Where(b => b.BookingId == id).Select(b => b.ItineraryId).FirstOrDefaultAsync();

            await TripScheduleWrite.Run(_context, tripId ?? 0, async () =>
            {
                var booking = await LoadBookingForWrite(id);
                if (booking.UserId != userId) throw new UnauthorizedAccessException();
                if (booking.Status == "Confirmed") return true;
                if (booking.Status != "Pending") throw new InvalidOperationException(AppConstants.ErrorMessages.BookingNotPending);
                if (booking.ItineraryId != tripId) throw new InvalidOperationException("Chuyến đi đã thay đổi. Vui lòng kiểm tra lại đơn.");

                var transaction = new PaymentTransaction
                {
                    BookingId = id,
                    Provider = "Mock",
                    TransactionReference = $"MOCK_{id}",
                    Amount = booking.DepositAmount,
                    Status = "Success",
                    CreatedAt = DateTime.UtcNow
                };
                if (tripId.HasValue)
                    await SyncItinerary(booking, tripId.Value, transaction.Amount, transaction.CreatedAt ?? DateTime.UtcNow);

                booking.Status = "Confirmed";
                _context.PaymentTransactions.Add(transaction);
                await _context.SaveChangesAsync();
                return true;
            });
        }

        private async Task<AccommodationBooking> LoadBookingForWrite(int id)
        {
            if (_context.Database.IsSqlServer())
                await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT BookingId FROM dbo.AccommodationBookings WITH (UPDLOCK,HOLDLOCK) WHERE BookingId={id}");
            return await _context.AccommodationBookings.Include(b => b.Property).SingleOrDefaultAsync(b => b.BookingId == id)
                ?? throw new KeyNotFoundException(AppConstants.ErrorMessages.BookingNotFound);
        }

        private async Task<(DateTime CheckIn, DateTime CheckOut)> GetTripDates(int tripId, int userId)
        {
            var dates = await _context.ItineraryDays.AsNoTracking()
                .Where(d => d.ItineraryId == tripId && d.Itinerary!.OwnerId == userId && d.Date.HasValue)
                .Select(d => d.Date!.Value).Distinct().OrderBy(d => d).ToListAsync();
            if (dates.Count < 2) throw new ArgumentException("Chọn chuyến của bạn có ít nhất hai ngày đã xác định.");
            return (dates[0].ToDateTime(TimeOnly.MinValue), dates[^1].ToDateTime(TimeOnly.MinValue));
        }

        public async Task CancelBookingAsync(int id, int userId)
        {
            var tripId = await _context.AccommodationBookings.AsNoTracking()
                .Where(b => b.BookingId == id).Select(b => b.ItineraryId).FirstOrDefaultAsync();
            await TripScheduleWrite.Run(_context, tripId ?? 0, async () =>
            {
                var booking = await LoadBookingForWrite(id);
                if (booking.UserId != userId) throw new UnauthorizedAccessException();
                if (booking.ItineraryId != tripId)
                    throw new InvalidOperationException("Chuyến đi đã thay đổi. Vui lòng thử lại.");
                if (booking.Status == "Cancelled") return true;

                booking.Status = "Cancelled";
                var activities = await _context.ItineraryDestinations
                    .Where(d => d.StayBookingId == id).ToListAsync();
                foreach (var activity in activities) activity.IsCancelled = true;
                var deposits = await _context.Expenses.Where(e => e.StayBookingId == id).ToListAsync();
                foreach (var deposit in deposits) deposit.IsStayBookingCancelled = true;
                if (activities.Count > 0 && tripId.HasValue)
                    await MarkEstimateOutdated(tripId.Value);
                await _context.SaveChangesAsync();
                return true;
            });
        }

        public async Task AddToItineraryAsync(int id, int itineraryId, int userId)
        {
            await TripScheduleWrite.Run(_context, itineraryId, async () =>
            {
                var booking = await LoadBookingForWrite(id);
                if (booking.UserId != userId) throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotBookingOwner);
                if (booking.Status != "Confirmed") throw new InvalidOperationException(AppConstants.ErrorMessages.RoomNotPaid);
                if (booking.ItineraryId.HasValue && booking.ItineraryId != itineraryId)
                    throw new InvalidOperationException("Đơn đã liên kết với chuyến khác.");
                if (booking.ItinerarySyncedAt.HasValue) return true;

                var paid = await _context.PaymentTransactions.Where(t => t.BookingId == id && t.Status == "Success")
                    .OrderBy(t => t.CreatedAt).FirstOrDefaultAsync();
                await SyncItinerary(booking, itineraryId, paid?.Amount ?? 0, paid?.CreatedAt ?? DateTime.UtcNow);
                await _context.SaveChangesAsync();
                return true;
            });
        }

        private async Task SyncItinerary(AccommodationBooking booking, int tripId, decimal paidAmount, DateTime paidAt)
        {
            var itinerary = await _context.Itineraries.Include(i => i.ItineraryDays)
                .SingleOrDefaultAsync(i => i.ItineraryId == tripId && i.OwnerId == booking.UserId)
                ?? throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotItineraryLeaderToAdd);
            var checkInDay = itinerary.ItineraryDays.OrderBy(d => d.DayNumber).FirstOrDefault(d => d.Date == DateOnly.FromDateTime(booking.CheckInDate));
            var checkOutDay = itinerary.ItineraryDays.OrderByDescending(d => d.DayNumber).FirstOrDefault(d => d.Date == DateOnly.FromDateTime(booking.CheckOutDate));
            if (checkInDay == null || checkOutDay == null)
                throw new InvalidOperationException("Chuyến đi cần có đúng ngày nhận và trả phòng của đơn.");

            var property = booking.Property!;
            // Older orders may already have been added by the previous manual flow.
            var legacyDescription = $"Cọc phòng khách sạn: {property.Name}";
            if (booking.ItineraryId == null && await _context.Expenses.AnyAsync(e => e.ItineraryId == tripId && e.Description == legacyDescription))
                throw new InvalidOperationException(AppConstants.ErrorMessages.PropertyAlreadyAddedToItinerary);

            await AddStayActivity(checkInDay.DayId, "Nhận phòng", booking.CheckInTime ?? ParseTime(property.CheckInTime, 14), property, booking.BookingId);
            await AddStayActivity(checkOutDay.DayId, "Trả phòng", booking.CheckOutTime ?? ParseTime(property.CheckOutTime, 12), property, booking.BookingId);

            if (paidAmount > 0)
            {
                var category = property.PropertyType.Contains("căn hộ", StringComparison.OrdinalIgnoreCase) ? "căn hộ"
                    : property.PropertyType.Contains("khách sạn", StringComparison.OrdinalIgnoreCase) ? "khách sạn" : "lưu trú";
                _context.Expenses.Add(new Expense
                {
                    ItineraryId = tripId, PaidByUserId = booking.UserId, Amount = paidAmount,
                    StayBookingId = booking.BookingId,
                    Category = "Chỗ ở", Description = $"Tiền {category} - {property.Name} (#{booking.BookingId})",
                    Date = paidAt.Date, CreatedAt = DateTime.UtcNow
                });
            }
            booking.ItineraryId = tripId;
            booking.ItinerarySyncedAt = DateTime.UtcNow;
            MarkEstimateOutdated(itinerary);
        }

        private async Task MarkEstimateOutdated(int tripId)
        {
            var itinerary = await _context.Itineraries.SingleOrDefaultAsync(t => t.ItineraryId == tripId);
            if (itinerary != null) MarkEstimateOutdated(itinerary);
        }

        private static void MarkEstimateOutdated(Itinerary itinerary)
        {
            var planning = PlannerPlaceBinding.ReadContext(itinerary.AiPlanningInputJson);
            if (planning?.Estimation != null)
            {
                planning.Estimation.ScheduleStatus = "outdated";
                itinerary.AiPlanningInputJson = System.Text.Json.JsonSerializer.Serialize(planning);
            }
        }

        private async Task AddStayActivity(int dayId, string label, TimeOnly time, Property property, int bookingId)
        {
            var rows = await _context.ItineraryDestinations.Where(d => d.DayId == dayId).ToListAsync();
            var activity = new ItineraryDestination
            {
                DayId = dayId, ActivityType = "logistics", ExpectedArrivalTime = time, StayBookingId = bookingId,
                Location = new Location
                {
                    Name = label, Address = property.Address, Latitude = (double)property.Latitude,
                    Longitude = (double)property.Longitude
                },
                Notes = property.Name
            };
            rows.Add(activity);
            int order = 0;
            foreach (var row in rows.OrderBy(r => r.ExpectedArrivalTime).ThenBy(r => r.VisitOrder))
                row.VisitOrder = ++order;
            _context.ItineraryDestinations.Add(activity);
        }

        private static TimeOnly ParseTime(string? value, int defaultHour)
            => TimeOnly.TryParse(value, out var time) ? time : new TimeOnly(defaultHour, 0);

        public async Task<IEnumerable<object>> GetHostTransactionsAsync(int hostId)
        {
            return await _context.AccommodationBookings
                .Include(b => b.Property)
                .Include(b => b.User)
                .Where(b => b.Property!.HostId == hostId)
                .OrderByDescending(b => b.CreatedAt)
                .Select(b => new {
                    b.BookingId,
                    PropertyName = b.Property!.Name,
                    CustomerName = b.User!.Username,
                    b.CheckInDate,
                    b.CheckOutDate,
                    b.TotalPrice,
                    b.Status,
                    b.CreatedAt
                })
                .ToListAsync();
        }

        public async Task<object> GetHostRevenueAsync(int hostId)
        {
            var confirmedBookings = await _context.AccommodationBookings
                .Include(b => b.Property)
                .Where(b => b.Property!.HostId == hostId && b.Status == "Confirmed")
                .ToListAsync();

            var totalRevenue = confirmedBookings.Sum(b => b.TotalPrice);
            
            var monthlyRevenue = confirmedBookings
                .Where(b => b.CreatedAt.HasValue)
                .GroupBy(b => new { b.CreatedAt!.Value.Year, b.CreatedAt.Value.Month })
                .Select(g => new {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Revenue = g.Sum(b => b.TotalPrice)
                })
                .OrderBy(r => r.Year).ThenBy(r => r.Month)
                .ToList();

            return new {
                TotalRevenue = totalRevenue,
                MonthlyRevenue = monthlyRevenue
            };
        }
    }
}
