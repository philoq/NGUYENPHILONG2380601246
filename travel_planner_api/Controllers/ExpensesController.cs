using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ExpensesController : ControllerBase
    {
        private readonly IExpenseService _expenseService;
        private readonly IItineraryService _itineraryService;

        public ExpensesController(IExpenseService expenseService, IItineraryService itineraryService)
        {
            _expenseService = expenseService;
            _itineraryService = itineraryService;
        }

        // GET: api/Expenses
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Expense>>> GetExpenses()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var expenses = await _expenseService.GetExpensesAsync(currentUserId);
            return Ok(expenses);
        }

        // GET: api/Expenses/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Expense>> GetExpense(int id)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId)) return Unauthorized();
            var expense = await _expenseService.GetExpenseAsync(id, currentUserId);
            if (expense == null)
            {
                return NotFound();
            }
            return Ok(expense);
        }

        // PUT: api/Expenses/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutExpense(int id, Expense expense)
        {
            if (id != expense.ExpenseId)
            {
                return BadRequest();
            }

            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _expenseService.PutExpenseAsync(id, expense, currentUserId);
            return NoContent();
        }

        // POST: api/Expenses
        [HttpPost]
        public async Task<IActionResult> PostExpense([FromBody] CreateExpenseRequest request)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _expenseService.PostExpenseAsync(request, currentUserId);
            return Ok(new { message = "Đã thêm khoản chi và chia tiền thành công!" });
        }

        // DELETE: api/Expenses/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteExpense(int id)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            int currentUserId = int.Parse(userIdString);

            await _expenseService.DeleteExpenseAsync(id, currentUserId);
            return NoContent();
        }

        // GET: api/Expenses/Itinerary/5/splits/summary
        [HttpGet("Itinerary/{itineraryId}/splits/summary")]
        public async Task<IActionResult> GetExpenseSummary(int itineraryId)
        {
            var userIdString = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userIdString == null) return Unauthorized();
            
            if (!await _itineraryService.HasAccessAsync(itineraryId, int.Parse(userIdString))) return Forbid();

            var summaries = await _expenseService.GetExpenseSummaryAsync(itineraryId, int.Parse(userIdString));
            return Ok(summaries);
        }
    }
}