using System.Threading.Tasks;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services
{
    public interface IPaymentService
    {
        // Generates a payment URL (e.g. VNPay Gateway URL)
        string CreatePaymentUrl(AccommodationBooking booking, string ipAddress);
        
        // Verifies the callback from payment gateway
        bool ValidateCallback(System.Collections.Generic.IDictionary<string, string> queryParameters);
    }
}
