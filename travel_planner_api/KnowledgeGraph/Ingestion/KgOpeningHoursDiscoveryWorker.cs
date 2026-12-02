namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgOpeningHoursDiscoveryWorker(IServiceScopeFactory scopes, ILogger<KgOpeningHoursDiscoveryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var processed = await scope.ServiceProvider.GetRequiredService<KgOpeningHoursDiscovery>().RunDue(stoppingToken);
                if (processed > 0) logger.LogInformation("Opening hours discovery processed {Count} places.", processed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Opening hours discovery could not run ({ErrorType}). Check SQL and Gemini configuration.",ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
