using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Host.Services;

internal sealed class OriginalCleanupWorker(IServiceScopeFactory scopes, ILogger<OriginalCleanupWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SharedOriginalStore>().CollectAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(e, "Original file cleanup deferred until the next pass.");
            }
        }
    }
}
