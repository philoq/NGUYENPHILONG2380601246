using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.DTOs;
using Microsoft.AspNetCore.Http;

namespace TravelPlannerAPI.Services
{
    public interface IBookingService
    {
        Task<int> CreateBookingAsync(CreateBookingDto dto, int userId);
        Task<object?> GetBookingAsync(int id, int userId);
        Task<IEnumerable<object>> GetMyBookingsAsync(int userId);
        Task<string> PaymentCallbackAsync(string vnp_TxnRef, string vnp_ResponseCode, string vnp_OrderInfo, IQueryCollection query);
        Task ConfirmPaymentAsync(int id, int userId);
        Task CancelBookingAsync(int id, int userId);
        Task AddToItineraryAsync(int id, int itineraryId, int userId);
        Task<IEnumerable<object>> GetHostTransactionsAsync(int hostId);
        Task<object> GetHostRevenueAsync(int hostId);
    }
}
