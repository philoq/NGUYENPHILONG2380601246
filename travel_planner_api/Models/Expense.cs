using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class Expense
{
    public string Category { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public int ExpenseId { get; set; }
    public int? StayBookingId { get; set; }
    public bool IsStayBookingCancelled { get; set; }

    public int ItineraryId { get; set; }

    public int PaidByUserId { get; set; }

    public decimal Amount { get; set; }

    public string? Description { get; set; }

    public DateTime? CreatedAt { get; set; }

    public virtual ICollection<ExpenseSplit> ExpenseSplits { get; set; } = new List<ExpenseSplit>();

    [JsonIgnore]
    public virtual Itinerary? Itinerary { get; set; }

    public virtual User? PaidByUser { get; set; }
}
