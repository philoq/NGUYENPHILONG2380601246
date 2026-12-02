using System;
using System.Collections.Generic;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services
{
    public class VnPayService : IPaymentService
    {
        // Mock implementation of VNPay Service
        public string CreatePaymentUrl(AccommodationBooking booking, string ipAddress)
        {
            // In a real scenario, this would use VNPay SDK/Libraries to sign data and generate URL.
            // For now, we return a mock URL.
            string transactionRef = Guid.NewGuid().ToString().Substring(0, 8);
            return $"https://sandbox.vnpayment.vn/paymentv2/vpcpay.html?vnp_Amount={(long)(booking.TotalPrice * 100)}&vnp_Command=pay&vnp_CreateDate={DateTime.Now:yyyyMMddHHmmss}&vnp_IpAddr={ipAddress}&vnp_OrderInfo=Booking_{booking.BookingId}&vnp_TxnRef={transactionRef}&vnp_ReturnUrl=http://localhost:5000/api/bookings/payment-callback";
        }

        public bool ValidateCallback(IDictionary<string, string> queryParameters)
        {
            // In a real scenario, this validates the vnp_SecureHash.
            // Mock: assume success if vnp_ResponseCode is 00.
            if (queryParameters.TryGetValue("vnp_ResponseCode", out var responseCode))
            {
                return responseCode == "00";
            }
            return false;
        }
    }
}
