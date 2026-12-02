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
    public class ExpenseService : IExpenseService
    {
        private readonly TravelPlannerDbContext _context;

        public ExpenseService(TravelPlannerDbContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<Expense>> GetExpensesAsync(int currentUserId)
        {
            var tripIds = _context.Itineraries.Participating(currentUserId).Select(i => i.ItineraryId);
            return await _context.Expenses
                .Where(e => tripIds.Contains(e.ItineraryId))
                .AsNoTracking()
                .Include(e => e.ExpenseSplits)
                .ToListAsync();
        }

        public async Task<Expense?> GetExpenseAsync(int id, int currentUserId)
        {
            var tripIds = _context.Itineraries.Participating(currentUserId).Select(i => i.ItineraryId);
            return await _context.Expenses.AsNoTracking().FirstOrDefaultAsync(e => e.ExpenseId == id &&
                tripIds.Contains(e.ItineraryId));
        }

        public async Task PutExpenseAsync(int id, Expense expense, int currentUserId)
        {
            var existingExpense = await _context.Expenses.FirstOrDefaultAsync(e => e.ExpenseId == id);
            if (existingExpense == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.ExpenseNotFound);
            if (!await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == existingExpense.ItineraryId))
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToEditExpense);

            var itinerary = await _context.Itineraries.FindAsync(existingExpense.ItineraryId);
            bool isOwner = itinerary?.OwnerId == currentUserId;
            var member = await _context.ItineraryMembers.FirstOrDefaultAsync(m => m.ItineraryId == existingExpense.ItineraryId && m.UserId == currentUserId && m.Status == "Accepted");
            bool isDeputy = member != null && (member.Role == "Deputy" || member.Role == "Admin");

            if (existingExpense.PaidByUserId != currentUserId && !isOwner && !isDeputy)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToEditExpense);
            }

            // Preserve itinerary, payer, creation metadata and split relationships from the server.
            existingExpense.Description = expense.Description;
            existingExpense.Amount = expense.Amount;
            existingExpense.Category = expense.Category;
            existingExpense.Date = expense.Date;
            
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!_context.Expenses.Any(e => e.ExpenseId == id))
                {
                    throw new KeyNotFoundException();
                }
                else
                {
                    throw;
                }
            }
        }

        public async Task PostExpenseAsync(CreateExpenseRequest request, int currentUserId)
        {
            var itinerary = await _context.Itineraries.FindAsync(request.ItineraryId);
            if (itinerary == null)
            {
                throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryDoesNotExist);
            }

            bool isOwner = itinerary.OwnerId == currentUserId;
            bool isMember = await _context.ItineraryMembers
                .AnyAsync(m => m.ItineraryId == request.ItineraryId && m.UserId == currentUserId && m.Status == "Accepted");

            if (!isOwner && !isMember)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotInItineraryCannotAddExpense);
            }

            var newExpense = new Expense
            {
                ItineraryId = request.ItineraryId,
                PaidByUserId = currentUserId,
                Description = request.Description,
                Amount = request.Amount,
                Date = request.ExpenseDate,
                CreatedAt = DateTime.UtcNow
            };

            _context.Expenses.Add(newExpense);
            await _context.SaveChangesAsync();

            var membersInTrip = await _context.ItineraryMembers
                .Where(m => m.ItineraryId == request.ItineraryId && m.Status == "Accepted")
                .Select(m => m.UserId)
                .ToListAsync();

            if (!membersInTrip.Contains(itinerary.OwnerId))
            {
                membersInTrip.Add(itinerary.OwnerId);
            }

            if (membersInTrip.Any())
            {
                decimal splitAmount = request.Amount / membersInTrip.Count;

                var splits = new List<ExpenseSplit>();
                foreach (var memberId in membersInTrip)
                {
                    splits.Add(new ExpenseSplit
                    {
                        ExpenseId = newExpense.ExpenseId,
                        OwedByUserId = memberId,
                        Amount = splitAmount
                    });
                }
                _context.ExpenseSplits.AddRange(splits);
                await _context.SaveChangesAsync();
            }
        }

        public async Task DeleteExpenseAsync(int id, int currentUserId)
        {
            var expense = await _context.Expenses.FindAsync(id);
            if (expense == null)
            {
                throw new KeyNotFoundException();
            }

            if (!await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == expense.ItineraryId))
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToDeleteExpense);

            var itinerary = await _context.Itineraries.FindAsync(expense.ItineraryId);
            bool isOwner = itinerary?.OwnerId == currentUserId;
            var member = await _context.ItineraryMembers.FirstOrDefaultAsync(m => m.ItineraryId == expense.ItineraryId && m.UserId == currentUserId && m.Status == "Accepted");
            bool isDeputy = member != null && (member.Role == "Deputy" || member.Role == "Admin");

            if (expense.PaidByUserId != currentUserId && !isOwner && !isDeputy)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToDeleteExpense);
            }

            var splits = _context.ExpenseSplits.Where(s => s.ExpenseId == id);
            _context.ExpenseSplits.RemoveRange(splits);

            _context.Expenses.Remove(expense);
            await _context.SaveChangesAsync();
        }

        public async Task<IEnumerable<DebtSummary>> GetExpenseSummaryAsync(int itineraryId, int currentUserId)
        {
            if (!await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == itineraryId))
                throw new UnauthorizedAccessException("Chỉ chủ chuyến hoặc thành viên đã tham gia được xem chi phí.");
            var expenses = await _context.Expenses
                .Include(e => e.ExpenseSplits)
                .ThenInclude(es => es.OwedByUser)
                .Include(e => e.PaidByUser)
                .Where(e => e.ItineraryId == itineraryId)
                .ToListAsync();

            if (!expenses.Any())
            {
                return new List<DebtSummary>();
            }

            var balances = new Dictionary<int, decimal>();
            var userNames = new Dictionary<int, string>();

            foreach (var expense in expenses)
            {
                if (expense.PaidByUser != null)
                {
                    if (!balances.ContainsKey(expense.PaidByUserId))
                        balances[expense.PaidByUserId] = 0;
                    if (!userNames.ContainsKey(expense.PaidByUserId))
                        userNames[expense.PaidByUserId] = expense.PaidByUser.FullName ?? expense.PaidByUser.Username;

                    balances[expense.PaidByUserId] += expense.Amount;
                }

                foreach (var split in expense.ExpenseSplits)
                {
                    if (!balances.ContainsKey(split.OwedByUserId))
                        balances[split.OwedByUserId] = 0;
                    if (!userNames.ContainsKey(split.OwedByUserId) && split.OwedByUser != null)
                        userNames[split.OwedByUserId] = split.OwedByUser.FullName ?? split.OwedByUser.Username;

                    balances[split.OwedByUserId] -= split.Amount;
                }
            }

            var debtors = balances.Where(b => b.Value < -0.01m).OrderBy(b => b.Value).ToList();
            var creditors = balances.Where(b => b.Value > 0.01m).OrderByDescending(b => b.Value).ToList();

            var debtSummaries = new List<DebtSummary>();

            int i = 0, j = 0;
            while (i < debtors.Count && j < creditors.Count)
            {
                var debtor = debtors[i];
                var creditor = creditors[j];

                decimal debtAmount = -debtor.Value;
                decimal creditAmount = creditor.Value;

                decimal settledAmount = Math.Min(debtAmount, creditAmount);

                debtSummaries.Add(new DebtSummary
                {
                    FromUserId = debtor.Key,
                    FromUserName = userNames.ContainsKey(debtor.Key) ? userNames[debtor.Key] : "Unknown",
                    ToUserId = creditor.Key,
                    ToUserName = userNames.ContainsKey(creditor.Key) ? userNames[creditor.Key] : "Unknown",
                    Amount = settledAmount
                });

                debtor = new KeyValuePair<int, decimal>(debtor.Key, debtor.Value + settledAmount);
                creditor = new KeyValuePair<int, decimal>(creditor.Key, creditor.Value - settledAmount);

                debtors[i] = debtor;
                creditors[j] = creditor;

                if (debtors[i].Value >= -0.01m) i++;
                if (creditors[j].Value <= 0.01m) j++;
            }

            return debtSummaries;
        }
    }
}
