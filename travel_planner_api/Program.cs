using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using System.IO;
using Scalar.AspNetCore;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Middlewares;

var builder = WebApplication.CreateBuilder(args);

// 1. Add Configuration Extensions
builder.Services.ConfigureDatabase(builder.Configuration);
builder.Services.ConfigureCors(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.ConfigureJwt(builder.Configuration);
builder.Services.AddApplicationServices();
builder.Services.ConfigureTrafficProtection(builder.Configuration);

// 2. Add API infrastructure
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
var kgArgument = args.FirstOrDefault(a => a.StartsWith("--kg-upgrade=", StringComparison.Ordinal) || a.StartsWith("--kg-operating-pilot=", StringComparison.Ordinal) ||
    a.StartsWith("--kg-pricing-pilot=",StringComparison.Ordinal) || a.StartsWith("--kg-pricing-pilot-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-access-pilot-report=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-access-source-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-access-source-import=",StringComparison.Ordinal) || a.StartsWith("--kg-access-source-probe=",StringComparison.Ordinal) || a.StartsWith("--kg-planner-preview=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-data-quality-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-data-quality-import=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-data-quality-refresh-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-data-quality-refresh-import=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-identity-sample-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-identity-sample-import=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-southern-references-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-southern-references-import=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-city-references-preview=",StringComparison.Ordinal) || a.StartsWith("--kg-city-references-import=",StringComparison.Ordinal) ||
    a.StartsWith("--kg-preview=", StringComparison.Ordinal) || a.StartsWith("--kg-import=", StringComparison.Ordinal) || a.StartsWith("--kg-collect=", StringComparison.Ordinal) || a.StartsWith("--kg-reparse=", StringComparison.Ordinal));
if (kgArgument != null)
{
    var parts = kgArgument.Split('=', 2);
    if (!int.TryParse(parts[1], out var kgEditorId)) throw new ArgumentException("Lệnh KG cần UserId được cấp quyền danh mục.");
    await TravelPlannerAPI.KnowledgeGraph.KnowledgeMaintenance.Run(app.Services, parts[0]["--kg-".Length..], kgEditorId);
    return;
}
var catalogSeedArgument = args.FirstOrDefault(a => a.StartsWith("--catalog-seed=", StringComparison.Ordinal) ||
    a.StartsWith("--catalog-danang-pending=", StringComparison.Ordinal) ||
    a.StartsWith("--catalog-danang-review=", StringComparison.Ordinal) ||
    a.StartsWith("--catalog-danang-gate=", StringComparison.Ordinal));
if (catalogSeedArgument != null)
{
    var parts = catalogSeedArgument.Split('=', 2);
    if (!int.TryParse(parts[1], out var editorId)) throw new ArgumentException("Lệnh danh mục cần UserId đã được cấp quyền.");
    await TravelPlannerAPI.Services.CatalogMaintenance.Run(app.Services, editorId, parts[0]);
    return;
}

// 3. Configure HTTP Request Pipeline
app.UseMiddleware<GlobalExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.MapScalarApiReference(options => {
        options.WithTitle("Travel Social Network API").WithTheme(ScalarTheme.DeepSpace);
    });
}

app.UseRouting();
app.UseCors("Web");

var wwwrootPath = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!Directory.Exists(wwwrootPath)) Directory.CreateDirectory(wwwrootPath);
app.Use(async (context, next) => {
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    if (context.Request.Path.StartsWithSegments("/uploads") &&
        !new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" }.Contains(Path.GetExtension(context.Request.Path.Value ?? ""), StringComparer.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(wwwrootPath),
    RequestPath = ""
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<TravelPlannerAPI.Hubs.LocationHub>("/locationHub", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<TravelPlannerAPI.Hubs.NotificationHub>("/notificationHub", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<TravelPlannerAPI.Hubs.PostHub>("/postHub", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<TravelPlannerAPI.Hubs.ItineraryHub>("/itineraryHub", options => options.CloseOnAuthenticationExpiration = true);

app.Run();
