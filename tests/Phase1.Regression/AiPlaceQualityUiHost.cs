using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Controllers;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Helpers;
using TravelPlannerAPI.Middlewares;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

// Explicit test executable only. Production API never registers this fixture service.
internal static class AiPlaceQualityUiHost
{
    public static async Task Run()
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {EnvironmentName="Testing"});
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(s=>s.Listen(IPAddress.Loopback,5207));
        builder.Configuration["Jwt:Key"]="IsolatedPlaceQualityUiFixtureKey123456789!";
        builder.Services.AddDbContext<TravelPlannerDbContext>(o=>o.UseInMemoryDatabase("quality-ui-"+Environment.ProcessId)
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        builder.Services.ConfigureJwt(builder.Configuration);
        builder.Services.AddApplicationServices();
        builder.Services.ConfigureTrafficProtection(builder.Configuration);
        builder.Services.AddCors(o=>o.AddPolicy("Fixture",p=>p.WithOrigins("http://127.0.0.1:3100").AllowAnyHeader().AllowAnyMethod()));
        builder.Services.AddScoped<IAiItineraryService,FixturePlanner>();
        builder.Services.AddControllers().AddApplicationPart(typeof(UsersController).Assembly);
        await using var app=builder.Build();
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            db.Users.Add(new User {UserId=1,Username="quality-ui",Email="fixture@example.invalid",PasswordHash=SecurityHelper.HashPassword("FixtureOnly123!")});
            db.LocationCatalogEntries.Add(new LocationCatalogEntry {Id=1,LocationId=1,
                Location=new Location {LocationId=1,Name="Bảo tàng mẫu nghiệm thu",Address="1 Đường Mẫu, Nha Trang"},
                NormalizedName=LocationCatalogService.Key("Bảo tàng mẫu nghiệm thu"),City="Nha Trang",CityKey=LocationCatalogService.Key("Nha Trang"),
                Status="approved",IsActive=true,VerificationScope="name_address",SourceUrl="https://example.invalid/fixture",SourceReviewedOn=new DateOnly(2026,11,24)});
            await db.SaveChangesAsync();
        }
        app.UseMiddleware<GlobalExceptionMiddleware>();app.UseRouting();app.UseCors("Fixture");app.UseAuthentication();app.UseAuthorization();app.UseRateLimiter();app.MapControllers();
        Console.WriteLine("ISOLATED QUALITY UI: http://127.0.0.1:5207; InMemory only; fixture login quality-ui / FixtureOnly123!");
        await app.RunAsync();
    }
    private sealed class FixturePlanner(TravelPlannerDbContext db):IAiItineraryService
    {
        public async Task<AiItineraryResponse?> GenerateItineraryAsync(AiItineraryRequest input)
        {
            var items=new List<AiItineraryDestination> {
                new() {LocationName="Bảo tàng mẫu nghiệm thu",Address="1 Đường Mẫu, Nha Trang",ExpectedArrivalTime="08:00",DurationMinutes=60,Notes="Dữ liệu nghiệm thu cô lập; không phải địa điểm thực tế."},
                new() {LocationName="Nhà hàng địa phương",Address="",ExpectedArrivalTime="10:00",DurationMinutes=60,Notes="Gợi ý chưa có cơ sở cụ thể."}};
            if((input.Preferences??"").Contains("conflict",StringComparison.OrdinalIgnoreCase))
                items.Add(new() {LocationName="Điểm sai thành phố mẫu",Address="2 Đường Mẫu, TP. Đà Nẵng",ExpectedArrivalTime="12:00",DurationMinutes=60,Notes="Dữ liệu cố tình sai để kiểm tra chặn lưu."});
            var plan=new AiItineraryResponse {Title="NGHIỆM THU CÔ LẬP · Nha Trang",PlanningInput=input,Days=[new(){DayNumber=1,Destinations=items}]};
            await new AiPlaceQuality(db).Apply(input.Destination,plan);
            return plan;
        }
        public Task<object> SaveGeneratedItineraryAsync(AiSaveRequest request,int currentUserId) =>
            new AiItineraryService(db,new GeminiService(new HttpClient(),new ConfigurationBuilder().Build())).SaveGeneratedItineraryAsync(request,currentUserId);
    }
}
