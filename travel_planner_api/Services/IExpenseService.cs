using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IExpenseService
    {
        Task<IEnumerable<Expense>> GetExpensesAsync(int currentUserId);
        Task<Expense?> GetExpenseAsync(int id, int currentUserId);
        Task PutExpenseAsync(int id, Expense expense, int currentUserId);
        Task PostExpenseAsync(CreateExpenseRequest request, int currentUserId);
        Task DeleteExpenseAsync(int id, int currentUserId);
        Task<IEnumerable<DebtSummary>> GetExpenseSummaryAsync(int itineraryId, int currentUserId);
    }
}
