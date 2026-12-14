using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>
/// Controleert op PostgreSQL dat alleen vanaf inschakeling aangemaakte processen
/// één mail krijgen. Oude records blijven uitgesloten bij een latere statusklok.
/// De e-mailservice is een testdubbel: er worden nooit echte mails verstuurd.
/// </summary>
[Collection("PostgreSQL API")]
public sealed class BlockageEmailEligibilityTests
{
    public static IEnumerable<object[]> CreationCases()
    {
        foreach (var process in new[] { "Order", "Shipment", "Transfer" })
        foreach (var minutesFromEnable in new[] { -120, -1, 0, 1 })
            yield return [process, minutesFromEnable];
    }

    /// <summary>
    /// Test oude importdata, vlak vóór, exact op en ná inschakeling voor elk proces.
    /// Ook als een oude status pas na inschakeling vastloopt, volgt geen mailpoging.
    /// Twee detectieruns mogen een toegestaan bericht maar één keer verzenden.
    /// </summary>
    [Theory]
    [MemberData(nameof(CreationCases))]
    public async Task OnlyRecordsCreatedSinceEnable_CanSendEmail(string process, int minutesFromEnable)
    {
        var database = new PostgresFixture();
        await database.InitializeAsync();
        try
        {
            // Alleen de expliciet aangeroepen detector met testmail mag draaien.
            // Stop de achtergrondworker voordat e-mail in deze test wordt aangezet.
            foreach (var worker in database.Factory.Services.GetServices<IHostedService>()
                         .OfType<BlockageDetectionWorker>())
                await worker.StopAsync(CancellationToken.None);

            var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
            var enabledAt = now.AddHours(-1);
            var createdAt = enabledAt.AddMinutes(minutesFromEnable);
            // Elk proces bereikt de drempel na inschakeling, ook oude records
            // waarvan de status opnieuw op Pending/Scheduled is gezet.
            var statusChangedAt = now.AddMinutes(-30);
            const int processId = 980601;
            await using (var db = database.CreateContext())
            {
                var settings = await db.BlockageEmailSettings.SingleAsync(x => x.Id == 1);
                settings.Enabled = true;
                settings.EnabledAt = enabledAt;
                settings.FloorManagerEmail = "floor-manager-ci@example.invalid";

                if (process is "Order" or "Shipment")
                {
                    db.Clients.Add(new Client { Id = processId, Name = "Eligibility client" });
                    db.Orders.Add(new Order
                    {
                        Id = processId, ClientId = processId, BillToClientId = processId,
                        ShipToClientId = processId, WarehouseId = 1,
                        Reference = "EMAIL-ELIGIBILITY", OrderStatus = process == "Order" ? "Pending" : "Shipped",
                        CreatedAt = createdAt, UpdatedAt = statusChangedAt, StatusChangedAt = statusChangedAt,
                        OrderDate = new DateOnly(2026, 12, 14), RequestDate = new DateOnly(2026, 12, 14)
                    });
                }
                if (process == "Shipment")
                    db.Shipments.Add(new Shipment
                    {
                        Id = processId, OrderId = processId, Reference = "EMAIL-ELIGIBILITY",
                        ShipmentStatus = "Scheduled", ShipmentDate = now,
                        CreatedAt = createdAt, UpdatedAt = statusChangedAt, StatusChangedAt = statusChangedAt
                    });
                if (process == "Transfer")
                    db.Transfers.Add(new Transfer
                    {
                        Id = processId, Reference = "EMAIL-ELIGIBILITY", FromLocationId = 1, ToLocationId = 2,
                        TransferStatus = "Scheduled", CreatedAt = createdAt,
                        UpdatedAt = statusChangedAt, StatusChangedAt = statusChangedAt
                    });
                await db.SaveChangesAsync();
            }

            var mail = new RecordingEmailService();
            await using (var db = database.CreateContext())
            {
                var detector = new BlockageDetectionService(db, mail,
                    NullLogger<BlockageDetectionService>.Instance, new FixedTimeProvider(now));
                await detector.CheckWarehouseAsync(1, CancellationToken.None);
                await detector.CheckWarehouseAsync(1, CancellationToken.None);
            }
            await using var verification = database.CreateContext();
            var notification = await verification.BlockageNotifications.SingleAsync(
                x => x.ProcessType == process && x.ProcessId == processId);
            var eligible = minutesFromEnable >= 0;
            Assert.Equal(eligible ? 1 : 0, mail.SentCount);
            Assert.Equal(eligible ? 1 : 0, notification.EmailAttempts);
            Assert.Equal(eligible, notification.EmailSentAt.HasValue);
            Assert.Null(notification.LastEmailError);
            Assert.Null(notification.EmailClaimToken);
            Assert.Null(notification.EmailClaimedAt);
        }
        finally
        {
            await database.DisposeAsync();
        }
    }

    private sealed class RecordingEmailService : IEmailService
    {
        public int SentCount { get; private set; }
        public Task SendAsync(string recipient, string subject, string text, string idempotencyKey,
            CancellationToken cancellationToken)
        {
            SentCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
