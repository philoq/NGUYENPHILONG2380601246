using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace TravelPlannerAPI.Extensions;

public static class TrafficProtectionExtensions
{
    public static IServiceCollection ConfigureTrafficProtection(this IServiceCollection services, IConfiguration config)
    {
        int Limit(string key, int fallback) => Math.Clamp(config.GetValue<int?>("TrafficLimits:" + key) ?? fallback, 1, 10000);
        var login = Limit("LoginPerMinute", 12);
        var registration = Limit("RegistrationPerMinute", 6);
        var generation = Limit("GenerationPerMinute", 6);
        var uploads = Limit("UploadsPerMinute", 10);
        var concurrentUploads = Limit("ConcurrentUploads", 4);
        services.AddRateLimiter(options => {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (ctx, ct) => {
                var seconds = ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay) ? Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)) : 5;
                ctx.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                await ctx.HttpContext.Response.WriteAsJsonAsync(new { code = "rate_limited", retryAfterSeconds = seconds,
                    message = $"Bạn thao tác quá nhanh hoặc hệ thống đang bận. Vui lòng thử lại sau {seconds} giây." }, ct);
            };
            void Window(string name, int limit, bool account)
            {
                options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
                    account ? "user:" + (context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous") : "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            }
            Window("login", login, false);
            Window("registration", registration, false);
            Window("ai-generation", generation, true);
            Window("candidate-changes", Limit("CandidateChangesPerMinute",12), true);
            Window("uploads", uploads, true);
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == "uploads"
                    ? RateLimitPartition.GetConcurrencyLimiter("upload-decode", _ => new ConcurrencyLimiterOptions { PermitLimit = concurrentUploads, QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter("other"));
        });
        return services;
    }
}
