
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Services;

/// <summary>
/// Registreert blokkades, maar verstuurt alleen mail voor processen die vanaf
/// de huidige inschakeling van e-mailmeldingen zijn aangemaakt.
/// </summary>
public sealed class BlockageDetectionService(
    CargoHubDbContext db,
    IEmailService emailService,
    ILogger<BlockageDetectionService> logger,
    TimeProvider? timeProvider = null)
{
    // Een vast claimvenster. Dit is langer dan de standaard
    // HttpClient-time-out van 100 seconden.
    private static readonly TimeSpan ClaimDuration = TimeSpan.FromMinutes(3);

    private DateTimeOffset UtcNow =>
        (timeProvider ?? TimeProvider.System).GetUtcNow();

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

        var now = UtcNow;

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
                x.CreatedAt,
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
                order.CreatedAt,
                order.StatusChangedAt,
                order.UpdatedAt,
                warehouse.OrderBlockageThresholdMinutes,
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
                    shipment.CreatedAt,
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
                shipment.CreatedAt,
                shipment.StatusChangedAt,
                shipment.UpdatedAt,
                warehouse.ShipmentBlockageThresholdMinutes,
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
                    transfer.CreatedAt,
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
                transfer.CreatedAt,
                transfer.StatusChangedAt,
                transfer.UpdatedAt,
                warehouse.TransferBlockageThresholdMinutes,
                cancellationToken);
        }
    }

    private async Task RegisterBlockageAsync(
        int warehouseId,
        string processType,
        int processId,
        DateTimeOffset createdAt,
        DateTimeOffset statusChangedAt,
        DateTimeOffset updatedAt,
        int thresholdMinutes,
        CancellationToken cancellationToken)
    {
        // Registreer de blokkade altijd, ook als e-mail uitstaat.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO blockage_notification
                (warehouse_id, process_type, process_id, status_changed_at, notified_at)
            VALUES
                ({warehouseId}, {processType}, {processId},
                 {statusChangedAt}, {UtcNow})
            ON CONFLICT (process_type, process_id, status_changed_at)
            DO NOTHING
            """,
            cancellationToken);

        var notification = await db.BlockageNotifications
            .AsNoTracking()
            .SingleAsync(
                x => x.ProcessType == processType
                    && x.ProcessId == processId
                    && x.StatusChangedAt == statusChangedAt,
                cancellationToken);

        if (notification.EmailSentAt.HasValue)
            return;

        // Controleer de actuele globale instelling.
        var settings = await db.BlockageEmailSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == 1,
                cancellationToken);

        if (settings?.Enabled != true || !settings.EnabledAt.HasValue)
            return;

        // Alleen records die vanaf deze inschakeling zijn aangemaakt mogen mailen.
        // Een nieuwe status of latere blokkade maakt een oud record niet nieuw.
        if (createdAt < settings.EnabledAt.Value)
            return;

        // De blokkade ontstaat op het moment dat de drempel wordt bereikt.
        var blockedAt = statusChangedAt.AddMinutes(thresholdMinutes);

        if (blockedAt < settings.EnabledAt.Value)
            return;

        // Claim de notificatie atomisch.
        var claimToken = Guid.NewGuid();
        var claimTime = UtcNow;
        var claimExpiredBefore = claimTime.Subtract(ClaimDuration);

        var claimedRows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE blockage_notification
            SET
                email_claim_token = {claimToken},
                email_claimed_at = {claimTime},
                email_attempts = email_attempts + 1
            WHERE id = {notification.Id}
              AND email_sent_at IS NULL
              AND (
                    email_claimed_at IS NULL
                    OR email_claimed_at < {claimExpiredBefore}
              )
            """,
            cancellationToken);

        if (claimedRows != 1)
            return;

        try
        {
            // Controleer opnieuw vlak vóór het versturen.
            var currentSettings = await db.BlockageEmailSettings
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == 1,
                    cancellationToken);

            if (currentSettings?.Enabled != true
                || currentSettings.EnabledAt != settings.EnabledAt)
            {
                await ReleaseClaimAsync(
                    notification.Id,
                    claimToken,
                    null,
                    cancellationToken);

                return;
            }

            // Gebruik het ingestelde e-mailadres van de floormanager.
            var floorManagerEmail = currentSettings.FloorManagerEmail;

            if (string.IsNullOrWhiteSpace(floorManagerEmail))
            {
                throw new InvalidOperationException(
                    "No floor manager email address is configured.");
            }

            var emailType = processType.ToLowerInvariant();

            var subject =
                $"CargoHub blockage detected: {emailType} #{processId}";

            var text = $"""
                A possible blockage has been detected in CargoHub.

                Type: {emailType}
                ID: {processId}
                Updated at: {updatedAt:O}
                Warehouse ID: {warehouseId}
                """;

            // Dezelfde notificatie krijgt bij iedere retry dezelfde sleutel.
            var idempotencyKey =
                $"blockage-notification/{notification.Id}";

            await emailService.SendAsync(
                floorManagerEmail.Trim(),
                subject,
                text,
                idempotencyKey,
                cancellationToken);

            // Alleen de worker die de claim bezit, mag deze afronden.
            var completedRows = await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE blockage_notification
                SET
                    email_sent_at = {UtcNow},
                    last_email_error = NULL,
                    email_claim_token = NULL,
                    email_claimed_at = NULL
                WHERE id = {notification.Id}
                  AND email_claim_token = {claimToken}
                """,
                cancellationToken);

            if (completedRows == 1)
            {
                logger.LogWarning(
                    "Blockage email sent for {ProcessType} {ProcessId} to the floor manager.",
                    processType,
                    processId);
            }
            else
            {
                logger.LogWarning(
                    "Email request completed, but claim ownership was lost for notification {NotificationId}.",
                    notification.Id);
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            // Laat de claim verlopen. Een volgende worker kan daarna
            // opnieuw proberen met dezelfde idempotency key.
            throw;
        }
        catch (Exception exception)
        {
            await ReleaseClaimAsync(
                notification.Id,
                claimToken,
                exception.Message,
                cancellationToken);

            logger.LogError(
                exception,
                "Failed to send blockage email for {ProcessType} {ProcessId}.",
                processType,
                processId);
        }
    }

    private async Task ReleaseClaimAsync(
        int notificationId,
        Guid claimToken,
        string? error,
        CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE blockage_notification
            SET
                email_claim_token = NULL,
                email_claimed_at = NULL,
                last_email_error = {error}
            WHERE id = {notificationId}
              AND email_claim_token = {claimToken}
            """,
            cancellationToken);
    }
}
