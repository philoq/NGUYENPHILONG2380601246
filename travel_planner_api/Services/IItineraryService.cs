using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public interface IItineraryService
    {
        Task<object?> GetFullItineraryAsync(int id, int currentUserId);
        Task DeleteItineraryAsync(int id, int currentUserId);
        Task<object> CloneItineraryAsync(int id, CloneRequest request, int currentUserId);
        Task<bool> HasAccessAsync(int itineraryId, int userId);
        Task FinalizeTripAsync(int templateId, FinalizeRequest request, int currentUserId);
        Task<object?> OptimizeItineraryAsync(int id, decimal lat, decimal lon);
        Task ApplyOptimizedAsync(int id, ApplyOptimizedRequest request, int currentUserId);
        Task SendMessageAsync(int id, ChatRequest request, int currentUserId);
    }
}

