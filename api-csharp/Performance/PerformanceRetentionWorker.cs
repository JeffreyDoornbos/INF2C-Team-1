namespace CargoHub.Api.Performance;

public sealed class PerformanceRetentionWorker(DailyPerformanceLogWriter writer, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await writer.RemoveExpiredAsync(clock.GetUtcNow(), stoppingToken);
                await Task.Delay(TimeSpan.FromHours(1), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
