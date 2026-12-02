using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.DTOs;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using TravelPlannerAPI.Services;
using System.Collections.Generic;
using System;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class BookingsController : ControllerBase
    {
        private readonly IBookingService _bookingService;

        public BookingsController(IBookingService bookingService)
        {
            _bookingService = bookingService;
        }

        [HttpPost]
        [Authorize]
        public async Task<ActionResult> CreateBooking([FromBody] CreateBookingDto dto)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            var bookingId = await _bookingService.CreateBookingAsync(dto, userId);
            return Ok(new { BookingId = bookingId });
        }

        [HttpGet("{id}")]
        [Authorize]
        public async Task<ActionResult> GetBooking(int id)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            var booking = await _bookingService.GetBookingAsync(id, userId);
            if (booking == null) return NotFound();
            return Ok(booking);
        }

        [HttpGet("MyBookings")]
        [Authorize]
        public async Task<ActionResult<IEnumerable<dynamic>>> GetMyBookings()
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            var bookings = await _bookingService.GetMyBookingsAsync(userId);
            return Ok(bookings);
        }

        [HttpGet("payment-callback")]
        public async Task<ActionResult> PaymentCallback([FromQuery] string vnp_TxnRef, [FromQuery] string vnp_ResponseCode, [FromQuery] string vnp_OrderInfo)
        {
            var status = await _bookingService.PaymentCallbackAsync(vnp_TxnRef, vnp_ResponseCode, vnp_OrderInfo, Request.Query);
            return Redirect($"yourapp://booking-result?status={status}");
        }

        [HttpPost("{id}/confirm")]
        [Authorize]
        public async Task<ActionResult> ConfirmPayment(int id)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            await _bookingService.ConfirmPaymentAsync(id, userId);
            return Ok(new { message = "Payment confirmed successfully" });
        }

        [HttpPost("{id}/cancel")]
        [Authorize]
        public async Task<ActionResult> CancelBooking(int id)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            await _bookingService.CancelBookingAsync(id, userId);
            return Ok(new { message = "Booking cancelled successfully" });
        }

        [HttpPost("{id}/add-to-itinerary")]
        [Authorize]
        public async Task<ActionResult> AddToItinerary(int id, [FromQuery] int itineraryId)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Unauthorized();
            }

            await _bookingService.AddToItineraryAsync(id, itineraryId, userId);
            return Ok(new { message = "Thêm vào chuyến đi thành công!" });
        }

        [HttpGet("Host/Transactions")]
        [Authorize]
        public async Task<ActionResult<IEnumerable<dynamic>>> GetHostTransactions()
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            var transactions = await _bookingService.GetHostTransactionsAsync(hostId);
            return Ok(transactions);
        }

        [HttpGet("Host/Revenue")]
        [Authorize]
        public async Task<ActionResult<dynamic>> GetHostRevenue()
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            var revenue = await _bookingService.GetHostRevenueAsync(hostId);
            return Ok(revenue);
        }
    }
}