
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Services;

public sealed class BlockageDetectionService(
    CargoHubDbContext db,
    IEmailService emailService,
    ILogger<BlockageDetectionService> logger)
{
    public async Task CheckWarehouseAsync(
        int warehouseId,
        CancellationToken cancellationToken)
    {
        var warehouse = await db.Warehouses
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == warehouseId,
                cancellationToken);

        if (warehouse is null)
            return;

        var now = DateTimeOffset.UtcNow;

        var orderThreshold = now.AddMinutes(
            -warehouse.OrderBlockageThresholdMinutes);

        var shipmentThreshold = now.AddMinutes(
            -warehouse.ShipmentBlockageThresholdMinutes);

        var transferThreshold = now.AddMinutes(
            -warehouse.TransferBlockageThresholdMinutes);

        var blockedOrders = await db.Orders
            .AsNoTracking()
            .Where(x =>
                x.WarehouseId == warehouseId &&
                x.OrderStatus == "Pending" &&
                x.StatusChangedAt < orderThreshold)
            .Select(x => new
            {
                x.Id,
                x.StatusChangedAt,
                x.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        foreach (var order in blockedOrders)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Order",
                order.Id,
                order.StatusChangedAt,
                order.UpdatedAt,
                cancellationToken);
        }

        var blockedShipments =
            await (
                from shipment in db.Shipments.AsNoTracking()
                join order in db.Orders.AsNoTracking()
                    on shipment.OrderId equals (int?)order.Id
                where order.WarehouseId == warehouseId
                    && shipment.ShipmentStatus == "Scheduled"
                    && shipment.StatusChangedAt < shipmentThreshold
                select new
                {
                    shipment.Id,
                    shipment.StatusChangedAt,
                    shipment.UpdatedAt
                })
            .ToListAsync(cancellationToken);

        foreach (var shipment in blockedShipments)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Shipment",
                shipment.Id,
                shipment.StatusChangedAt,
                shipment.UpdatedAt,
                cancellationToken);
        }

        var blockedTransfers =
            await (
                from transfer in db.Transfers.AsNoTracking()
                join location in db.Locations.AsNoTracking()
                    on transfer.FromLocationId equals location.Id
                where location.WarehouseId == warehouseId
                    && transfer.TransferStatus == "Scheduled"
                    && transfer.StatusChangedAt < transferThreshold
                select new
                {
                    transfer.Id,
                    transfer.StatusChangedAt,
                    transfer.UpdatedAt
                })
            .ToListAsync(cancellationToken);

        foreach (var transfer in blockedTransfers)
        {
            await RegisterBlockageAsync(
                warehouseId,
                "Transfer",
                transfer.Id,
                transfer.StatusChangedAt,
                transfer.UpdatedAt,
                cancellationToken);
        }
    }

    private async Task RegisterBlockageAsync(
        int warehouseId,
        string processType,
        int processId,
        DateTimeOffset statusChangedAt,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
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

        var notification = await db.BlockageNotifications
            .SingleAsync(
                x => x.ProcessType == processType
                    && x.ProcessId == processId
                    && x.StatusChangedAt == statusChangedAt,
                cancellationToken);

        if (notification.EmailSentAt.HasValue)
            return;

        var rootEmail = await db.Accounts
            .AsNoTracking()
            .Where(x => x.Role == "root")
            .OrderBy(x => x.Id)
            .Select(x => x.Email)
            .FirstOrDefaultAsync(cancellationToken);

        notification.EmailAttempts++;

        await db.SaveChangesAsync(cancellationToken);

        try
        {
            if (string.IsNullOrWhiteSpace(rootEmail))
            {
                throw new InvalidOperationException(
                    "No root account email address is configured.");
            }

            var emailType = processType.ToLowerInvariant();

            var subject = $"CargoHub blockage detected: {emailType} #{processId}";

            var text = $"""
                A possible blockage has been detected in CargoHub.

                Type: {emailType}
                ID: {processId}
                Updated at: {updatedAt:O}
                Warehouse ID: {warehouseId}
                """;

            await emailService.SendAsync(
                rootEmail,
                subject,
                text,
                cancellationToken);

            notification.EmailSentAt = DateTimeOffset.UtcNow;
            notification.LastEmailError = null;

            await db.SaveChangesAsync(cancellationToken);

            logger.LogWarning(
                "Blockage email sent for {ProcessType} {ProcessId} to root account.",
                processType,
                processId);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            notification.LastEmailError = exception.Message;

            await db.SaveChangesAsync(cancellationToken);

            logger.LogError(
                exception,
                "Failed to send blockage email for {ProcessType} {ProcessId}.",
                processType,
                processId);
        }
    }
}
