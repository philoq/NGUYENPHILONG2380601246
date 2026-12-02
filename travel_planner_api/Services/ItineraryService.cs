using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public class ItineraryService : IItineraryService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly GeminiService _geminiService;
        private readonly IWeatherService _weatherService;

        public ItineraryService(TravelPlannerDbContext context, IConfiguration configuration, GeminiService geminiService, IWeatherService weatherService)
        {
            _context = context;
            _geminiService = geminiService;
            _weatherService = weatherService;
        }

                public async Task<bool> HasAccessAsync(int itineraryId, int userId)
        {
            var itinerary = await _context.Itineraries.Include(i => i.ItineraryMembers).FirstOrDefaultAsync(i => i.ItineraryId == itineraryId);
            if (itinerary == null) return false;
            if (itinerary.IsPublic == true || itinerary.OwnerId == userId) return true;
            return itinerary.ItineraryMembers.Any(m => m.UserId == userId && m.Status == "Accepted");
        }

        public async Task<object?> GetFullItineraryAsync(int id, int currentUserId)
        {
            var itinerary = await _context.Itineraries
                .Include(i => i.ItineraryDays.OrderBy(d => d.DayNumber))
                    .ThenInclude(d => d.ItineraryDestinations.OrderBy(dest => dest.VisitOrder))
                        .ThenInclude(dest => dest.Location)
                .Include(i => i.ItineraryMembers)
                    .ThenInclude(m => m.User)
                .Include(i => i.Expenses)
                    .ThenInclude(e => e.PaidByUser)
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.ItineraryId == id);

            if (itinerary == null) return null;

            bool isOwner = itinerary.OwnerId == currentUserId;
            var currentMember = itinerary.ItineraryMembers.FirstOrDefault(m => m.UserId == currentUserId && m.Status == "Accepted");
            bool isMember = currentMember != null;
            bool isPublic = itinerary.IsPublic == true;

            if (!isOwner && !isMember && !isPublic)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.NotAuthorizedToViewItinerary);
            }

            string myRole = "Viewer";
            if (isOwner) myRole = "Owner";
            else if (isMember) myRole = currentMember!.Role ?? "Member";

            return new
            {
                itineraryId = itinerary.ItineraryId,
                title = itinerary.Title,
                totalFund = isOwner || isMember ? (decimal?)itinerary.TotalFund : null,
                startDate = itinerary.StartDate,
                ownerId = itinerary.OwnerId,
                myRole = myRole,
                isTemplate = itinerary.IsTemplate,
                aiPlanningContext = isOwner || isMember ? TripEstimateService.ReadSavedContext(itinerary) : null,
                itineraryDays = itinerary.ItineraryDays.OrderBy(d => d.DayNumber).Select(d => new {
                    dayId = d.DayId,
                    dayNumber = d.DayNumber,
                    date = d.Date,
                    itineraryDestinations = d.ItineraryDestinations.OrderBy(dest => dest.VisitOrder).Select(dest => new {
                        destinationId = dest.DestinationId,
                        location = new
                        {
                            name = dest.Location?.Name ?? "Chưa rõ địa điểm",
                            address = dest.Location?.Address ?? "",
                            latitude = dest.Location?.Latitude,
                            longitude = dest.Location?.Longitude
                        },
                        expectedArrivalTime = dest.ExpectedArrivalTime,
                        durationMinutes = dest.DurationMinutes,
                        notes = dest.Notes,
                        activityType = dest.ActivityType,
                        isCancelled = dest.IsCancelled,
                        openingHoursStatus = dest.OpeningHoursStatus,
                        visitOrder = dest.VisitOrder
                    })
                }),
                itineraryMembers = itinerary.ItineraryMembers.Where(_ => isOwner || isMember).Select(m => new {
                    userId = m.UserId,
                    user = new { 
                        username = m.User?.Username,
                        avatarUrl = m.User?.AvatarUrl,
                        fullName = m.User?.FullName
                    },
                    role = m.Role,
                    status = m.Status
                }),
                expenses = itinerary.Expenses.Where(_ => isOwner || isMember).Select(e => new {
                    expenseId = e.ExpenseId,
                    description = e.Description,
                    amount = e.Amount,
                    createdAt = e.CreatedAt,
                    paidByUser = new { username = e.PaidByUser?.Username }
                })
            };
        }

        public async Task DeleteItineraryAsync(int id, int currentUserId)
        {
            var itinerary = await _context.Itineraries
                .Include(i => i.ItineraryDays)
                    .ThenInclude(d => d.ItineraryDestinations)
                .Include(i => i.ItineraryMembers)
                .Include(i => i.Expenses)
                .FirstOrDefaultAsync(i => i.ItineraryId == id);

            if (itinerary == null)
            {
                throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryNotFound);
            }

            if (itinerary.OwnerId != currentUserId)
            {
                throw new UnauthorizedAccessException(AppConstants.ErrorMessages.OnlyLeaderCanDeleteItinerary);
            }

            foreach (var day in itinerary.ItineraryDays)
            {
                _context.ItineraryDestinations.RemoveRange(day.ItineraryDestinations);
            }
            _context.ItineraryDays.RemoveRange(itinerary.ItineraryDays);
            _context.ItineraryMembers.RemoveRange(itinerary.ItineraryMembers);
            
            var expenseIds = itinerary.Expenses.Select(e => e.ExpenseId).ToList();
            var expenseSplits = _context.ExpenseSplits.Where(es => expenseIds.Contains(es.ExpenseId));
            _context.ExpenseSplits.RemoveRange(expenseSplits);

            _context.Expenses.RemoveRange(itinerary.Expenses);

            var chats = _context.ChatMessages.Where(c => c.ItineraryId == id);
            _context.ChatMessages.RemoveRange(chats);

            var linkedPosts = await _context.Posts.Where(p => p.ItineraryId == id).ToListAsync();
            foreach (var post in linkedPosts)
            {
                post.ItineraryId = null;
                post.IsItineraryDeleted = true;
            }

            var clonedItineraries = await _context.Itineraries.Where(i => i.OriginalItineraryId == id).ToListAsync();
            foreach (var clone in clonedItineraries)
            {
                clone.OriginalItineraryId = null;
            }

            _context.Itineraries.Remove(itinerary);
            await _context.SaveChangesAsync();
        }

        public async Task<object> CloneItineraryAsync(int id, CloneRequest request, int currentUserId)
        {
            if (!await _context.Itineraries.Readable(currentUserId).AnyAsync(i => i.ItineraryId == id))
                throw new UnauthorizedAccessException("Không được phép sao chép chuyến đi này.");
            var canReadPrivateData = await _context.Itineraries.Participating(currentUserId).AnyAsync(i => i.ItineraryId == id);
            if (request.IncludeExpenses && !canReadPrivateData)
                throw new UnauthorizedAccessException("Chỉ người tham gia chuyến được sao chép chi phí.");
            var original = await _context.Itineraries
                .Include(i => i.ItineraryDays)
                    .ThenInclude(d => d.ItineraryDestinations)
                .Include(i => i.Expenses)
                .FirstOrDefaultAsync(i => i.ItineraryId == id);

            if (original == null)
                throw new KeyNotFoundException(AppConstants.ErrorMessages.OriginalItineraryNotFound);

            int? dayOffset = null;
            if (request.StartDate.HasValue && original.StartDate.HasValue)
            {
                dayOffset = request.StartDate.Value.DayNumber - original.StartDate.Value.DayNumber;
            }

            var newItinerary = new Itinerary
            {
                OwnerId = currentUserId,
                Title = !string.IsNullOrWhiteSpace(request.Title) ? request.Title : original.Title + " (Bản sao)",
                StartDate = request.StartDate ?? original.StartDate,
                EndDate = original.EndDate.HasValue && dayOffset.HasValue ? original.EndDate.Value.AddDays(dayOffset.Value) : original.EndDate,
                Budget = canReadPrivateData ? original.Budget : null,
                ImageUrl = original.ImageUrl,
                TotalFund = request.IncludeExpenses ? original.TotalFund : 0,
                PackingListJson = canReadPrivateData ? original.PackingListJson : null,
                OriginalItineraryId = original.ItineraryId,
                ProvinceCode = original.ProvinceCode,
                IsPublic = false,
                CreatedAt = DateTime.UtcNow,
                IsTemplate = false
            };

            _context.Itineraries.Add(newItinerary);
            await _context.SaveChangesAsync();

            foreach (var originalDay in original.ItineraryDays)
            {
                var newDay = new ItineraryDay
                {
                    ItineraryId = newItinerary.ItineraryId,
                    DayNumber = originalDay.DayNumber,
                    Date = (originalDay.Date != null && dayOffset.HasValue) ? originalDay.Date.Value.AddDays(dayOffset.Value) : originalDay.Date
                };

                _context.ItineraryDays.Add(newDay);
                await _context.SaveChangesAsync();

                if (originalDay.ItineraryDestinations != null)
                {
                    foreach (var originalDest in originalDay.ItineraryDestinations)
                    {
                        var newDest = new ItineraryDestination
                        {
                            DayId = newDay.DayId,
                            LocationId = originalDest.LocationId,
                            Latitude = originalDest.Latitude,
                            Longitude = originalDest.Longitude,
                            CostEstimation = request.IncludeExpenses ? originalDest.CostEstimation : 0,
                            VisitOrder = originalDest.VisitOrder,
                            ExpectedArrivalTime = originalDest.ExpectedArrivalTime,
                            DurationMinutes = originalDest.DurationMinutes,
                            ActivityType = originalDest.ActivityType,
                            OpeningHoursStatus = null,
                            Notes = originalDest.Notes
                        };
                        _context.ItineraryDestinations.Add(newDest);
                    }
                }
            }

            if (request.IncludeExpenses && original.Expenses != null)
            {
                foreach (var originalExpense in original.Expenses)
                {
                    var newExpense = new Expense
                    {
                        ItineraryId = newItinerary.ItineraryId, 
                        PaidByUserId = currentUserId,           
                        Category = originalExpense.Category,
                        Date = dayOffset.HasValue ? originalExpense.Date.AddDays(dayOffset.Value) : originalExpense.Date,
                        Amount = originalExpense.Amount,
                        Description = originalExpense.Description,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.Expenses.Add(newExpense);
                }
            }

            var newMember = new ItineraryMember
            {
                ItineraryId = newItinerary.ItineraryId,
                UserId = currentUserId,
                Role = "Owner",
                Status = "Accepted",
                JoinedAt = DateTime.UtcNow
            };
            _context.ItineraryMembers.Add(newMember);

            await _context.SaveChangesAsync();

            return new
            {
                message = "Đã lưu bản sao thành công!",
                newItineraryId = newItinerary.ItineraryId
            };
        }

        public async Task FinalizeTripAsync(int templateId, FinalizeRequest request, int currentUserId)
        {
            var template = await _context.Itineraries
                .Include(i => i.ItineraryDays)
                    .ThenInclude(d => d.ItineraryDestinations)
                .SingleOrDefaultAsync(i => i.ItineraryId == templateId && i.OwnerId == currentUserId);

            if (template == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryNotFound);

            var realItinerary = new Itinerary
            {
                OwnerId = currentUserId,
                Title = request.NewTitle,
                ProvinceCode = template.ProvinceCode,
                StartDate = template.StartDate,
                EndDate = template.EndDate,
                IsTemplate = false,
                OriginalItineraryId = template.OriginalItineraryId,
                CreatedAt = DateTime.UtcNow
            };

            _context.Itineraries.Add(realItinerary);
            await _context.SaveChangesAsync();

            if (template.ItineraryDays != null)
            {
                foreach (var oldDay in template.ItineraryDays)
                {
                    var newDay = new ItineraryDay
                    {
                        ItineraryId = realItinerary.ItineraryId,
                        DayNumber = oldDay.DayNumber,
                        Date = oldDay.Date
                    };

                    if (oldDay.ItineraryDestinations != null)
                    {
                        foreach (var oldDest in oldDay.ItineraryDestinations)
                        {
                            var newDest = new ItineraryDestination
                            {
                                LocationId = oldDest.LocationId,
                                VisitOrder = oldDest.VisitOrder,
                                ExpectedArrivalTime = oldDest.ExpectedArrivalTime,
                                DurationMinutes = oldDest.DurationMinutes,
                                ActivityType = oldDest.ActivityType,
                                OpeningHoursStatus = null,
                                Notes = oldDest.Notes
                            };
                            newDay.ItineraryDestinations.Add(newDest);
                        }
                    }
                    _context.ItineraryDays.Add(newDay);
                }
            }

            var newMember = new ItineraryMember
            {
                ItineraryId = realItinerary.ItineraryId,
                UserId = currentUserId,
                Role = "Owner",
                Status = "Accepted",
                JoinedAt = DateTime.UtcNow
            };
            _context.ItineraryMembers.Add(newMember);

            await _context.SaveChangesAsync();
        }

        public async Task<object?> OptimizeItineraryAsync(int id, decimal lat, decimal lon)
        {
            var itinerary = await _context.Itineraries
                .Include(i => i.ItineraryDays.OrderBy(d => d.DayNumber))
                    .ThenInclude(d => d.ItineraryDestinations.OrderBy(dest => dest.VisitOrder))
                        .ThenInclude(dest => dest.Location)
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.ItineraryId == id);

            if (itinerary == null) throw new KeyNotFoundException(AppConstants.ErrorMessages.ItineraryNotFound);

            var itineraryDto = new
            {
                title = itinerary.Title,
                days = itinerary.ItineraryDays.OrderBy(d => d.DayNumber).Select(d => new
                {
                    dayNumber = d.DayNumber,
                    date = d.Date,
                    destinations = d.ItineraryDestinations.OrderBy(dest => dest.VisitOrder).Select(dest => new
                    {
                        locationName = dest.Location?.Name,
                        expectedArrivalTime = dest.ExpectedArrivalTime,
                        notes = dest.Notes
                    })
                })
            };
            string currentItineraryJson = JsonSerializer.Serialize(itineraryDto);

            string weatherJson = "";
            if (itinerary.StartDate.HasValue)
            {
                var weatherObj = await _weatherService.GetWeatherForecastAsync(lat, lon, new DateTime(itinerary.StartDate.Value, new TimeOnly(0, 0)));
                if (weatherObj != null)
                {
                    weatherJson = JsonSerializer.Serialize(weatherObj);
                }
            }

            if (string.IsNullOrEmpty(weatherJson))
            {
                weatherJson = "Weather forecast unavailable. Assume normal conditions.";
            }

            var optimizedJson = await _geminiService.OptimizeItineraryAsync(currentItineraryJson, weatherJson);

            if (string.IsNullOrEmpty(optimizedJson))
            {
                throw new Exception(AppConstants.ErrorMessages.AiOptimizationError);
            }

            bool isSame = true;
            try {
                using var currentDoc = JsonDocument.Parse(currentItineraryJson);
                using var optimizedDoc = JsonDocument.Parse(optimizedJson);

                var curDays = currentDoc.RootElement.GetProperty("days").EnumerateArray().ToList();
                var optDays = optimizedDoc.RootElement.GetProperty("days").EnumerateArray().ToList();

                if (curDays.Count != optDays.Count) isSame = false;
                else {
                    for(int i = 0; i < curDays.Count; i++) {
                        var cDay = curDays[i];
                        var oDay = optDays[i];
                        var cDests = cDay.GetProperty("destinations").EnumerateArray().ToList();
                        var oDests = oDay.GetProperty("destinations").EnumerateArray().ToList();
                        if (cDests.Count != oDests.Count) { isSame = false; break; }
                        for(int j = 0; j < cDests.Count; j++) {
                            if (cDests[j].GetProperty("locationName").GetString() != oDests[j].GetProperty("locationName").GetString()) {
                                isSame = false; break;
                            }
                        }
                        if (!isSame) break;
                    }
                }
            } catch {
                isSame = false;
            }

            if (isSame) {
                return new { isAlreadyOptimized = true, message = "Lịch trình hiện tại đã tối ưu!" };
            }

            return optimizedJson;
        }

        public async Task ApplyOptimizedAsync(int id, ApplyOptimizedRequest request, int currentUserId)
        {
            var itinerary = await _context.Itineraries
                .Include(i => i.ItineraryDays)
                    .ThenInclude(d => d.ItineraryDestinations)
                        .ThenInclude(dest => dest.Location)
                .FirstOrDefaultAsync(i => i.ItineraryId == id);

            if (itinerary == null) throw new KeyNotFoundException();

            foreach (var day in itinerary.ItineraryDays)
            {
                var destsToRemove = day.ItineraryDestinations.Where(d => d.Location?.Name != "Check in" && d.Location?.Name != "Check out").ToList();
                _context.ItineraryDestinations.RemoveRange(destsToRemove);
            }
            await _context.SaveChangesAsync();

            var days = request.OptimizedData.GetProperty("days").EnumerateArray();
            foreach (var d in days)
            {
                int dayNum = d.GetProperty("dayNumber").GetInt32();
                var day = itinerary.ItineraryDays.FirstOrDefault(x => x.DayNumber == dayNum);
                if (day == null)
                {
                    day = new ItineraryDay { ItineraryId = id, DayNumber = dayNum, Date = itinerary.StartDate?.AddDays(dayNum - 1) };
                    _context.ItineraryDays.Add(day);
                    await _context.SaveChangesAsync(); 
                }

                if (d.TryGetProperty("destinations", out var dests))
                {
                    int order = 1;
                    foreach (var dest in dests.EnumerateArray())
                    {
                        string timeStr = dest.TryGetProperty("expectedArrivalTime", out var time) && time.ValueKind == JsonValueKind.String ? time.GetString() ?? "08:00" : "08:00";
                        TimeOnly? parsedTime = TimeOnly.TryParse(timeStr, out var t) ? t : new TimeOnly(8, 0);

                        var newDest = new ItineraryDestination
                        {
                            DayId = day.DayId,
                            VisitOrder = order++,
                            ExpectedArrivalTime = parsedTime,
                            Notes = dest.TryGetProperty("notes", out var note) ? note.GetString() : ""
                        };

                        string locName = dest.TryGetProperty("locationName", out var name) ? name.GetString() ?? "Unnamed" : "Unnamed";
                        if (locName == "Check in" || locName == "Check out") continue; 
                        
                        string address = dest.TryGetProperty("address", out var addr) ? addr.GetString() ?? "" : "";

                        var location = await _context.Locations.FirstOrDefaultAsync(l => l.Name == locName);
                        if (location == null)
                        {
                            location = new Location { Name = locName, Address = address };
                            _context.Locations.Add(location);
                            await _context.SaveChangesAsync();
                        }

                        newDest.LocationId = location.LocationId;
                        _context.ItineraryDestinations.Add(newDest);
                    }
                }
            }
            
            await _context.SaveChangesAsync();

            var updatedItinerary = await _context.Itineraries
                .Include(i => i.ItineraryDays)
                    .ThenInclude(d => d.ItineraryDestinations)
                .FirstOrDefaultAsync(i => i.ItineraryId == id);
                
            if (updatedItinerary != null)
            {
                foreach (var day in updatedItinerary.ItineraryDays)
                {
                    var sortedDests = day.ItineraryDestinations.OrderBy(d => d.ExpectedArrivalTime).ToList();
                    for (int i = 0; i < sortedDests.Count; i++)
                    {
                        sortedDests[i].VisitOrder = i + 1;
                    }
                }
                await _context.SaveChangesAsync();
            }
        }

        public async Task SendMessageAsync(int id, ChatRequest request, int currentUserId)
        {
            if (!await _context.Itineraries.AnyAsync(i => i.ItineraryId == id &&
                (i.OwnerId == currentUserId || i.ItineraryMembers.Any(m => m.UserId == currentUserId && m.Status == "Accepted"))))
                throw new UnauthorizedAccessException("Only accepted trip members can send messages.");
            if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000)
                throw new ArgumentException("Message must contain 1 to 4000 characters.");
            var newMessage = new ChatMessage
            {
                ItineraryId = id,
                UserId = currentUserId,
                Message = request.Message,
                CreatedAt = DateTime.UtcNow
            };

            _context.ChatMessages.Add(newMessage);
            await _context.SaveChangesAsync();

            if (request.Message.Contains("@chatbot", StringComparison.OrdinalIgnoreCase))
            {
                var itinerary = await _context.Itineraries
                    .Include(i => i.ItineraryDays)
                        .ThenInclude(d => d.ItineraryDestinations)
                            .ThenInclude(dest => dest.Location)
                    .FirstOrDefaultAsync(i => i.ItineraryId == id);

                if (itinerary != null)
                {
                    if (_geminiService.UsesOllama || _geminiService.GeminiConfigured)
                    {
                        try
                        {
                            var promptBuilder = new StringBuilder();
                            promptBuilder.AppendLine("You are a helpful travel assistant chatbot.");
                            promptBuilder.AppendLine($"The user is planning a trip called '{itinerary.Title}'.");
                            promptBuilder.AppendLine("Here is the current itinerary:");
                            foreach (var day in itinerary.ItineraryDays.OrderBy(d => d.DayNumber))
                            {
                                promptBuilder.AppendLine($"- Day {day.DayNumber} ({day.Date?.ToString("yyyy-MM-dd")}):");
                                foreach (var dest in day.ItineraryDestinations.OrderBy(d => d.VisitOrder))
                                {
                                    promptBuilder.AppendLine($"  * {dest.Location?.Name} at {dest.ExpectedArrivalTime}");
                                }
                            }
                            promptBuilder.AppendLine("Answer the user's question concisely based on this itinerary context.");
                            
                            var combinedPrompt = promptBuilder.ToString() + "\n\nUser Question:\n" + request.Message;

                            var botReply = await _geminiService.ChatAsync(combinedPrompt);

                            if (!string.IsNullOrEmpty(botReply))
                            {
                                var botMessage = new ChatMessage
                                {
                                    ItineraryId = id,
                                    UserId = null,
                                    Message = botReply,
                                    CreatedAt = DateTime.UtcNow
                                };
                                _context.ChatMessages.Add(botMessage);
                                await _context.SaveChangesAsync();
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Gemini Error: {ex.Message}");
                            var botMessage = new ChatMessage
                            {
                                ItineraryId = id,
                                UserId = null,
                                Message = $"Xin lỗi, có lỗi nội b�?khi gọi AI: {ex.Message}",
                                CreatedAt = DateTime.UtcNow
                            };
                            _context.ChatMessages.Add(botMessage);
                            await _context.SaveChangesAsync();
                        }
                    }
                }
            }
        }
    }
}
