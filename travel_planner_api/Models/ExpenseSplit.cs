using System;
using System.Collections.Generic;

namespace TravelPlannerAPI.Models;

public partial class ExpenseSplit
{
    public int SplitId { get; set; }

    public int ExpenseId { get; set; }

    public int OwedByUserId { get; set; }

    public decimal Amount { get; set; }

    public virtual Expense Expense { get; set; } = null!;

    public virtual User OwedByUser { get; set; } = null!;
}
