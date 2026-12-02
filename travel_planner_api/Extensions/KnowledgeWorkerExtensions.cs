using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Extensions;

// Only the standalone worker host calls this. API still resolves the same scoped services
// for administration, preview and explicitly requested actions, without starting loops.
public static class KnowledgeWorkerExtensions
{
    public static IServiceCollection AddKnowledgeBackgroundWorkers(this IServiceCollection services,IConfiguration config)
    {
        if(config.GetValue("KnowledgeGraph:Workers:Enabled",true))
        {
            services.AddHostedService<KgIngestionWorker>();
            services.AddHostedService<KgAddressScheduleWorker>();
            if(config.GetValue<bool>(KgOpeningHoursDiscovery.Prefix+":Enabled"))
                services.AddHostedService<KgOpeningHoursDiscoveryWorker>();
        }
        return services;
    }
}
