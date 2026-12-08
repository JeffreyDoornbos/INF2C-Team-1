
using CargoHub.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Services;

public sealed class BlockageDetectionService(
    CargoHubDbContext db,
    ILogger<BlockageDetectionService> logger)
{
    private const int BlockageThresholdMinutes = 15;

    public async Task CheckWarehouseAsync(
        int warehouseId,
        CancellationToken cancellationToken)
    {
        var warehouseExists = await db.Warehouses
            .AsNoTracking()
            .AnyAsync(x => x.Id == warehouseId, cancellationToken);

        if (!warehouseExists)
            return;

        var threshold = DateTimeOffset.UtcNow
            .AddMinutes(-BlockageThresholdMinutes);

        // Orders die langer dan 15 minuten Pending zijn.
        var blockedOrders = await db.Orders
            .AsNoTracking()
            .Where(x =>
                x.WarehouseId == warehouseId &&
                x.OrderStatus == "Pending" &&
                x.StatusChangedAt < threshold)
            .Select(x => new { x.Id, x.StatusChangedAt })
            .ToListAsync(cancellationToken);

        foreach (var order in blockedOrders)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Order",
                order.Id,
                order.StatusChangedAt,
                cancellationToken);
        }

        // Shipments die langer dan 15 minuten Scheduled zijn.
        // Het magazijn wordt bepaald via de gekoppelde order.
        var blockedShipments =
            await (
                from shipment in db.Shipments.AsNoTracking()
                join order in db.Orders.AsNoTracking()
                    on shipment.OrderId equals (int?)order.Id
                where order.WarehouseId == warehouseId
                    && shipment.ShipmentStatus == "Scheduled"
                    && shipment.StatusChangedAt < threshold
                select new
                {
                    shipment.Id,
                    shipment.StatusChangedAt
                })
            .ToListAsync(cancellationToken);

        foreach (var shipment in blockedShipments)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Shipment",
                shipment.Id,
                shipment.StatusChangedAt,
                cancellationToken);
        }

        // Transfers die langer dan 15 minuten Scheduled zijn.
        // Het magazijn wordt bepaald via de bronlocatie.
        var blockedTransfers =
            await (
                from transfer in db.Transfers.AsNoTracking()
                join location in db.Locations.AsNoTracking()
                    on transfer.FromLocationId equals location.Id
                where location.WarehouseId == warehouseId
                    && transfer.TransferStatus == "Scheduled"
                    && transfer.StatusChangedAt < threshold
                select new
                {
                    transfer.Id,
                    transfer.StatusChangedAt
                })
            .ToListAsync(cancellationToken);

        foreach (var transfer in blockedTransfers)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Transfer",
                transfer.Id,
                transfer.StatusChangedAt,
                cancellationToken);
        }
    }

    private async Task RegisterBlockageAsync(
        int warehouseId,
        string processType,
        int processId,
        DateTimeOffset statusChangedAt,
        CancellationToken cancellationToken)
    {
        // De unieke index voorkomt dubbele registraties,
        // ook wanneer een controle gelijktijdig wordt uitgevoerd.
        var rowsAffected = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO blockage_notification
                (warehouse_id, process_type, process_id, status_changed_at, notified_at)
            VALUES
                ({warehouseId}, {processType}, {processId},
                 {statusChangedAt}, {DateTimeOffset.UtcNow})
            ON CONFLICT (process_type, process_id, status_changed_at)
            DO NOTHING
            """,
            cancellationToken);

        // Alleen loggen wanneer deze blokkade nieuw is geregistreerd.
        if (rowsAffected > 0)
        {
            logger.LogWarning(
                "Blockage detected for {ProcessType} {ProcessId} in warehouse {WarehouseId}",
                processType,
                processId,
                warehouseId);
        }
    }
}
