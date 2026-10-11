namespace StandaloneSpectator;

public sealed class StatsFlushService : BackgroundService
{
    readonly StatsCollector stats;
    public StatsFlushService(StatsCollector stats) => this.stats = stats;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                stats.Save();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            await stats.StopHistoryAsync();
            stats.Save();
        }
    }
}
