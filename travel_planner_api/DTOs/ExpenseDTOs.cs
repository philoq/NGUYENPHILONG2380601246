using System;

namespace TravelPlannerAPI.DTOs
{
    public class CreateExpenseRequest
    {
        public int ItineraryId { get; set; }
        public string Description { get; set; } = null!;
        public decimal Amount { get; set; }
        public DateTime ExpenseDate { get; set; }
    }

    public class UpdateExpenseRequest : CreateExpenseRequest { }

    public class DebtSummary
    {
        public int FromUserId { get; set; }
        public string FromUserName { get; set; } = string.Empty;
        public int ToUserId { get; set; }
        public string ToUserName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }
}