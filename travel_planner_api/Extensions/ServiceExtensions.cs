using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using System.Text;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Extensions
{
    public static class ServiceExtensions
    {
        public static void ConfigureCors(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
        {
            var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
            if (isDevelopment)
                origins = origins.Concat(new[] { "http://localhost:3000", "http://localhost:3001", "http://localhost:3002" }).ToArray();

            services.AddCors(options =>
            {
                options.AddPolicy("Web", policyBuilder =>
                {
                    policyBuilder.WithOrigins(origins)
                                 .AllowAnyMethod()
                                 .AllowAnyHeader()
                                 .WithExposedHeaders("Retry-After")
                                 .AllowCredentials(); // SignalR often needs this
                });
            });
        }

        public static void ConfigureDatabase(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddDbContext<TravelPlannerDbContext>(options =>
                options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"),
                    sqlOptions => sqlOptions.EnableRetryOnFailure(
                        maxRetryCount: 5,
                        maxRetryDelay: TimeSpan.FromSeconds(30),
                        errorNumbersToAdd: null)));
            services.AddDbContext<KnowledgeGraphDbContext>(options => options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"), sql => {
                    sql.MigrationsHistoryTable("__KgMigrationsHistory"); sql.EnableRetryOnFailure();
                }));
        }

        public static void ConfigureJwt(this IServiceCollection services, IConfiguration configuration)
        {
            var secretKey = configuration["Jwt:Key"];
            if (string.IsNullOrWhiteSpace(secretKey) || Encoding.UTF8.GetByteCount(secretKey) < 32)
                throw new InvalidOperationException("Configure Jwt:Key with at least 32 bytes.");

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
                        ValidateIssuer = false,
                        ValidateAudience = false,
                        ValidateLifetime = true
                    };
                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = context =>
                        {
                            var path = context.HttpContext.Request.Path;
                            var token = context.Request.Query["access_token"];
                            if (!string.IsNullOrEmpty(token) &&
                                (path.StartsWithSegments("/locationHub") || path.StartsWithSegments("/itineraryHub") ||
                                 path.StartsWithSegments("/notificationHub") || path.StartsWithSegments("/postHub")))
                                context.Token = token;
                            return Task.CompletedTask;
                        }
                    };
                });
        }

        public static void AddKnowledgeGraphServices(this IServiceCollection services)
        {
            // Register built-in services
            services.AddHttpClient();
            services.AddHttpClient<KgOpeningHoursDiscovery>();
            services.AddHttpContextAccessor();
            services.AddScoped<CatalogAccess>();
            services.AddScoped<LocationCatalogService>();
            services.AddScoped<AiPlaceCandidates>();
            services.AddSingleton(KgOntology.Default);
            services.AddScoped<KnowledgeGraphService>();
            services.AddScoped<KgOperationalEligibility>();
            services.AddScoped<KgOperatingReview>();
            services.AddScoped<KgVisitValidation>();
            services.AddScoped<KgPricingService>();
            services.AddScoped<KgPricingReview>();
            services.AddScoped<KgPricingIntake>();
            services.AddScoped<KgAccessReview>();
            services.AddScoped<KgOperatingEvidence>();
            services.AddScoped<KgRouting>();
            services.AddScoped<KgPlannerValidation>();
            services.AddScoped<KgPlannerCandidates>();
            services.AddScoped<KgPlannerReadiness>();
            services.AddScoped<KgTravelProfiles>();
            services.AddScoped<KgTravelProfilePilot>();
            services.AddScoped<KgIdentityProjection>();
            services.AddScoped<KgSourceUpdates>();
            services.AddScoped<KgOperations>();
            services.AddScoped<KgRetention>();
            services.AddScoped<KgRetentionExecution>();
            services.AddScoped<KgDecisionPolicy>();
            services.AddScoped<KgDecisionRuns>();
            services.AddScoped<KgControlledPublication>();
            services.AddScoped<KgDataQualityPilot>();
            services.AddScoped<KgAccessPilot>();
            services.AddScoped<KgAccessSourcePilot>();
            services.AddScoped<IKgRouteProvider, KgOsrmProvider>();
            services.AddHttpClient<WikidataClient>().ConfigurePrimaryHttpMessageHandler(WikidataClient.CreateHandler);
            services.AddHttpClient<OsmSupplementClient>().ConfigurePrimaryHttpMessageHandler(OsmSupplementClient.CreateHandler);
            services.AddHttpClient<PhotonClient>().ConfigurePrimaryHttpMessageHandler(PhotonClient.CreateHandler);
            services.AddScoped<PlaceDiscovery>();
            services.AddHttpClient("OsmDiscovery", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(4);
                client.MaxResponseContentBufferSize = 1024 * 1024;
            })
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            services.AddScoped<IPlaceEvidenceProvider,OverpassProvider>();
            services.AddScoped<IPlaceEvidenceProvider,PhotonProvider>();
            services.AddScoped<KgOsmSupplement>();
            services.AddScoped<KgSupplementStaging>();
            services.AddScoped<KgSupplementReview>();
            services.AddScoped<KgApprovedPlaceFields>();
            services.AddScoped<KgPlaceQualityService>();
            services.AddScoped<KgQualityAutoFill>();
            services.AddHttpClient<AddressSourceClient>().ConfigurePrimaryHttpMessageHandler(AddressSourceClient.CreateHandler);
            services.AddScoped<KgDatanlaEvidence>();
            services.AddScoped<KgAddressDiscovery>();
            services.AddScoped<KgAddressSchedule>();
            services.AddScoped<IKgAddressScheduleBatch,KgAddressScheduleBatch>();
            services.AddScoped<KgIngestionService>();
            services.AddScoped<KgRecurringSchedule>();
            services.AddScoped<KgPublicationService>();
            services.AddScoped<IKgCatalogSynchronizer, KgCatalogSynchronizer>();
        }

        public static void AddApplicationServices(this IServiceCollection services)
        {
            services.AddKnowledgeGraphServices();
            services.AddSingleton<CandidateChangeCache>();
            services.AddScoped<AiCandidateChangeService>();
            services.AddDataProtection();
            services.AddScoped<PlanSnapshotService>();
            services.AddSingleton<TravelMapService>();
            services.AddSingleton<GooglePlacesService>();
            services.AddSingleton<AutomaticDalatRoutes>();
            services.AddSingleton<AiGenerationCache>();
            services.AddSignalR();
            services.AddSingleton<TravelPlannerAPI.Hubs.TripConnectionRegistry>();
            
            // Register custom services
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<IPostService, PostService>();
            services.AddScoped<IItineraryService, ItineraryService>();
            services.AddScoped<PostItinerarySharing>();
            services.AddScoped<IItineraryDayService, ItineraryDayService>();
            services.AddScoped<IItineraryDestinationService, ItineraryDestinationService>();
            services.AddScoped<IItineraryMemberService, ItineraryMemberService>();
            services.AddScoped<IExpenseService, ExpenseService>();
            services.AddScoped<ILocationService, LocationService>();
            services.AddScoped<IPropertyService, PropertyService>();
            services.AddScoped<IBookingService, BookingService>();
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<IAiItineraryService, AiItineraryService>();

            // External APIs
            services.AddScoped<IPaymentService, VnPayService>();
            services.AddScoped<IWeatherService, WeatherService>();
            services.AddHttpClient<GeminiService>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        }
    }
}
