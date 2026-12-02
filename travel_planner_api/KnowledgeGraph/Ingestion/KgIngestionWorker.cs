using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgIngestionWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<KgIngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var instance=Guid.NewGuid().ToString("N");var nextSchedule=DateTime.MinValue;var nextHeartbeat=DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(2);
            try
            {
                if (config.GetValue<bool>("KnowledgeGraph:IngestionEnabled"))
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<KnowledgeGraphDbContext>();
                    if (db.Database.IsRelational() && (await db.Database.GetPendingMigrationsAsync(stoppingToken)).Any()) delay = TimeSpan.FromSeconds(15);
                    else
                    {
                        var recurring=scope.ServiceProvider.GetRequiredService<KgRecurringSchedule>();
                        if(DateTime.UtcNow>=nextSchedule){await recurring.Tick(stoppingToken);nextSchedule=DateTime.UtcNow.AddSeconds(30);}
                        if(await scope.ServiceProvider.GetRequiredService<KgIngestionService>().ExecuteNext(stoppingToken))delay=TimeSpan.FromMilliseconds(200);
                        if(DateTime.UtcNow>=nextHeartbeat){await recurring.Heartbeat(instance,"cycle_ok",stoppingToken);nextHeartbeat=DateTime.UtcNow.AddSeconds(30);}
                        await scope.ServiceProvider.GetRequiredService<KgDatanlaEvidence>().ExecuteNext(stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (DbUpdateConcurrencyException) { /* Editor cancellation or another worker owns this checkpoint. */ }
            catch (Exception ex)
            {
                logger.LogWarning("KG collector step deferred ({ExceptionType}); persisted checkpoints will be retried.", ex.GetType().Name);
                if(DateTime.UtcNow>=nextHeartbeat)
                {
                    try
                    {
                        using var reportScope=scopes.CreateScope();
                        await reportScope.ServiceProvider.GetRequiredService<KgRecurringSchedule>().Heartbeat(instance,"cycle_error",stoppingToken);
                        nextHeartbeat=DateTime.UtcNow.AddSeconds(30);
                    }
                    catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
                    catch(Exception heartbeatError){logger.LogWarning("KG heartbeat write deferred ({ExceptionType}); operational status may remain unavailable.",heartbeatError.GetType().Name);}
                }
                delay = TimeSpan.FromSeconds(15);
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
