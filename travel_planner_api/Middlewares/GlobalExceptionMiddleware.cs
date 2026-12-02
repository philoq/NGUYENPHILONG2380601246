using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace TravelPlannerAPI.Middlewares
{
    public class GlobalExceptionMiddleware
    {
        private readonly RequestDelegate _next;

        public GlobalExceptionMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                await HandleExceptionAsync(context, ex);
            }
        }

        private static Task HandleExceptionAsync(HttpContext context, Exception exception)
        {
            context.Response.ContentType = "application/json";
            if (exception is TravelPlannerAPI.Services.AiBusyException)
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = "5";
                return context.Response.WriteAsJsonAsync(new { code = "ai_busy", retryAfterSeconds = 5, message = exception.Message });
            }
            if (exception is TravelPlannerAPI.Services.ScheduleConflictException schedule)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                return context.Response.WriteAsync(JsonSerializer.Serialize(new {
                    message = schedule.Message, code = "schedule_conflict", conflicts = schedule.Conflicts.Select(c => new {
                        code = c.Code, destinationId = c.DestinationId, message = c.Message
                    })
                }));
            }

            var statusCode = StatusCodes.Status500InternalServerError;
            var message = exception.Message;

            switch (exception)
            {
                case TravelPlannerAPI.Services.UploadLimitException:
                    statusCode = StatusCodes.Status413PayloadTooLarge;
                    break;
                case TravelPlannerAPI.Services.AiSaveConflictException:
                case TravelPlannerAPI.Services.CandidateChangeConflictException:
                    statusCode = StatusCodes.Status409Conflict;
                    break;
                case TravelPlannerAPI.Services.AiSavedTripDeletedException:
                    statusCode = StatusCodes.Status410Gone;
                    break;
                case Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException:
                    statusCode = StatusCodes.Status409Conflict;
                    message = "Dữ liệu đã thay đổi. Hãy tải lại trước khi lưu hoặc duyệt.";
                    break;
                case TimeoutException:
                    statusCode = StatusCodes.Status504GatewayTimeout;
                    break;
                case System.Net.Http.HttpRequestException:
                    statusCode = StatusCodes.Status502BadGateway;
                    break;
                case KeyNotFoundException:
                    statusCode = StatusCodes.Status404NotFound;
                    break;
                case UnauthorizedAccessException:
                    statusCode = StatusCodes.Status403Forbidden;
                    break;
                case ArgumentException:
                case System.ComponentModel.DataAnnotations.ValidationException:
                case InvalidOperationException:
                    statusCode = StatusCodes.Status400BadRequest;
                    break;
                default:
                    statusCode = StatusCodes.Status500InternalServerError;
                    break;
            }

            context.Response.StatusCode = statusCode;

            var result = JsonSerializer.Serialize(new { message = message });
            return context.Response.WriteAsync(result);
        }
    }
}
