namespace Qbeat.Api;

// Deletes expired cache rows on a timer. Singleton, so it opens a scope per tick for the DbContext.
public sealed class CachePurger(IServiceScopeFactory scopes, IConfiguration config, ILogger<CachePurger> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(config.GetValue("Cache:PurgeIntervalMinutes", 60));
        using var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var removed = await scope.ServiceProvider.GetRequiredService<Cache>().PurgeExpiredAsync(stoppingToken);
                logger.LogInformation("Purged {Count} expired cache entries", removed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Cache purge failed"); // an unhandled exception would stop the host
            }
        }
    }
}
