namespace AIMonitoring.Service;

internal sealed class AutomaticQuotaRefresh(AntigravityQuotaRefresh refresh) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            refresh.TryAutomatic();
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
