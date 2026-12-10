
using CargoHub.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Services;

public sealed class BlockageDetectionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<BlockageDetectionWorker> logger,
    TimeProvider timeProvider)
    : BackgroundService
{
    private readonly Dictionary<int, DateTimeOffset> lastChecked = new();

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        logger.LogInformation("Blockage detection worker started.");

        // Meteen bij het starten controleren.
        await CheckWarehousesAsync(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await CheckWarehousesAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            // Normaal stoppen van de applicatie.
        }
    }

    private async Task CheckWarehousesAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<CargoHubDbContext>();

            var warehouses = await db.Warehouses
                .AsNoTracking()
                .Select(x => new
                {
                    x.Id,
                    x.BlockageCheckIntervalMinutes
                })
                .ToListAsync(cancellationToken);

            var now = timeProvider.GetUtcNow();

            var existingIds = warehouses
                .Select(x => x.Id)
                .ToHashSet();

            foreach (var oldId in lastChecked.Keys
                         .Where(id => !existingIds.Contains(id))
                         .ToList())
            {
                lastChecked.Remove(oldId);
            }

            foreach (var warehouse in warehouses)
            {
                if (warehouse.BlockageCheckIntervalMinutes < 1)
                {
                    logger.LogWarning(
                        "Invalid blockage check interval for warehouse {WarehouseId}",
                        warehouse.Id);
                    continue;
                }

                if (lastChecked.TryGetValue(
                        warehouse.Id,
                        out var previousCheck) &&
                    now - previousCheck <
                    TimeSpan.FromMinutes(
                        warehouse.BlockageCheckIntervalMinutes))
                {
                    continue;
                }

                try
                {
                    using var warehouseScope =
                        scopeFactory.CreateScope();

                    var detector = warehouseScope.ServiceProvider
                        .GetRequiredService<BlockageDetectionService>();

                    await detector.CheckWarehouseAsync(
                        warehouse.Id,
                        cancellationToken);

                    lastChecked[warehouse.Id] = now;
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        exception,
                        "Blockage check failed for warehouse {WarehouseId}",
                        warehouse.Id);
                }
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to retrieve warehouses for blockage detection.");
        }
    }
}
