
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>Test de blokkadedetectie rechtstreeks op PostgreSQL.</summary>
[Collection("PostgreSQL API")]
public sealed class BlockageDetectionTests(PostgresFixture fixture)
{
    private sealed class RecordingEmailService : IEmailService
    {
        public List<(string Recipient, string Subject, string Text, string IdempotencyKey)> SentEmails { get; } = [];

        public Task SendAsync(
            string recipient,
            string subject,
            string text,
            string idempotencyKey,
            CancellationToken cancellationToken)
        {
            SentEmails.Add((recipient, subject, text, idempotencyKey));
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task CheckWarehouse_OldBlockages_AreRegisteredOnlyOnce_WithoutSendingEmails()
    {
        var oldTime = DateTimeOffset.UtcNow.AddMinutes(-20);

        await using (var db = fixture.CreateContext())
        {
            db.Clients.Add(new Client
            {
                Id = 701,
                Name = "Blockage test client"
            });

            db.Orders.Add(new Order
            {
                Id = 701,
                ClientId = 701,
                ShipToClientId = 701,
                BillToClientId = 701,
                WarehouseId = 1,
                Reference = "BLOCK-ORDER-701",
                OrderStatus = "Pending",
                StatusChangedAt = oldTime,
                OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
                RequestDate = DateOnly.FromDateTime(DateTime.UtcNow)
            });

            db.Shipments.Add(new Shipment
            {
                Id = 701,
                Reference = "BLOCK-SHIPMENT-701",
                OrderId = 701,
                ShipmentDate = oldTime,
                ShipmentType = "Standard",
                ShipmentStatus = "Scheduled",
                StatusChangedAt = oldTime,
                CarrierName = "Test carrier",
                ShippingMethod = "Road",
                PaymentType = "Prepaid"
            });

            db.Locations.AddRange(
                new Location { Id = 701, WarehouseId = 1, Code = "BLOCK-SOURCE" },
                new Location { Id = 702, WarehouseId = 1, Code = "BLOCK-DESTINATION" });

            db.Transfers.Add(new Transfer
            {
                Id = 701,
                Reference = "BLOCK-TRANSFER-701",
                FromLocationId = 701,
                ToLocationId = 702,
                TransferStatus = "Scheduled",
                StatusChangedAt = oldTime
            });

            await db.SaveChangesAsync();
        }

        var emailService = new RecordingEmailService();

        await using (var db = fixture.CreateContext())
        {
            var service = new BlockageDetectionService(
                db,
                emailService,
                NullLogger<BlockageDetectionService>.Instance);

            await service.CheckWarehouseAsync(1, CancellationToken.None);
            await service.CheckWarehouseAsync(1, CancellationToken.None);
        }

        await using (var verification = fixture.CreateContext())
        {
            var notifications = await verification.BlockageNotifications
                .AsNoTracking()
                .Where(x => x.ProcessId == 701)
                .OrderBy(x => x.ProcessType)
                .ToListAsync();

            Assert.Equal(3, notifications.Count);
            Assert.Contains(notifications, x => x.ProcessType == "Order");
            Assert.Contains(notifications, x => x.ProcessType == "Shipment");
            Assert.Contains(notifications, x => x.ProcessType == "Transfer");

            Assert.All(notifications, notification =>
            {
                Assert.Null(notification.EmailSentAt);
                Assert.Equal(0, notification.EmailAttempts);
                Assert.Null(notification.LastEmailError);
                Assert.Null(notification.EmailClaimToken);
                Assert.Null(notification.EmailClaimedAt);
            });
        }

        Assert.Empty(emailService.SentEmails);
    }

    [Fact]
    public async Task CheckWarehouse_BlockageThresholdReachedAfterEmailEnabled_SendsEmailOnlyOnce()
    {
        bool hadPreviousSettings = false;
        bool previousEnabled = false;
        DateTimeOffset? previousEnabledAt = null;
        string? previousFloorManagerEmail = null;

        const string floorManagerEmail = "floor-manager-ci@example.invalid";

        // Leg het inschakelmoment na bestaande fixturedata; de testklok
        // schuift daarna door totdat alleen deze nieuwe order vastloopt.
        var enabledAt = DateTimeOffset.UtcNow.AddMinutes(1);

        try
        {
            int thresholdMinutes;

            await using (var db = fixture.CreateContext())
            {
                var warehouse = await db.Warehouses
                    .SingleAsync(x => x.Id == 1);

                thresholdMinutes = warehouse.OrderBlockageThresholdMinutes;

                Assert.True(thresholdMinutes > 0);

                var settings = await db.BlockageEmailSettings
                    .SingleOrDefaultAsync(x => x.Id == 1);

                hadPreviousSettings = settings is not null;

                if (settings is null)
                {
                    settings = new BlockageEmailSettings { Id = 1 };
                    db.BlockageEmailSettings.Add(settings);
                }
                else
                {
                    previousEnabled = settings.Enabled;
                    previousEnabledAt = settings.EnabledAt;
                    previousFloorManagerEmail = settings.FloorManagerEmail;
                }

                settings.Enabled = true;
                settings.EnabledAt = enabledAt;
                settings.FloorManagerEmail = floorManagerEmail;

                db.Clients.Add(new Client
                {
                    Id = 704,
                    Name = "Post-enable blockage test client"
                });

                // Zowel de aanmaak als de blokkade vinden na inschakeling plaats.
                var statusChangedAt = enabledAt.AddSeconds(1);

                db.Orders.Add(new Order
                {
                    Id = 704,
                    ClientId = 704,
                    ShipToClientId = 704,
                    BillToClientId = 704,
                    WarehouseId = 1,
                    Reference = "BLOCK-ORDER-704",
                    OrderStatus = "Pending",
                    CreatedAt = statusChangedAt,
                    StatusChangedAt = statusChangedAt,
                    OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
                    RequestDate = DateOnly.FromDateTime(DateTime.UtcNow)
                });

                await db.SaveChangesAsync();
            }

            var emailService = new RecordingEmailService();

            await using (var db = fixture.CreateContext())
            {
                var service = new BlockageDetectionService(
                    db,
                    emailService,
                    NullLogger<BlockageDetectionService>.Instance,
                    new FixedTimeProvider(enabledAt.AddMinutes(thresholdMinutes + 2)));

                // Twee detectieruns mogen maar één e-mail versturen.
                await service.CheckWarehouseAsync(1, CancellationToken.None);
                await service.CheckWarehouseAsync(1, CancellationToken.None);
            }

            await using (var verification = fixture.CreateContext())
            {
                var notification = await verification.BlockageNotifications
                    .AsNoTracking()
                    .SingleAsync(x =>
                        x.ProcessType == "Order" &&
                        x.ProcessId == 704);

                Assert.NotNull(notification.EmailSentAt);
                Assert.Equal(1, notification.EmailAttempts);
                Assert.Null(notification.LastEmailError);
                Assert.Null(notification.EmailClaimToken);
                Assert.Null(notification.EmailClaimedAt);
            }

            Assert.Single(emailService.SentEmails);

            var sentEmail = emailService.SentEmails.Single();

            Assert.Equal(floorManagerEmail, sentEmail.Recipient);
            Assert.Contains("Type: order", sentEmail.Text);
            Assert.Contains("ID: 704", sentEmail.Text);
            Assert.Contains("Updated at:", sentEmail.Text);

            Assert.Equal(
                "blockage-notification/" + await GetNotificationIdAsync(704),
                sentEmail.IdempotencyKey);
        }
        finally
        {
            // Herstel de oorspronkelijke instellingen, ook als de test faalt.
            await using var cleanup = fixture.CreateContext();

            var settings = await cleanup.BlockageEmailSettings
                .SingleOrDefaultAsync(x => x.Id == 1);

            if (settings is not null)
            {
                if (hadPreviousSettings)
                {
                    settings.Enabled = previousEnabled;
                    settings.EnabledAt = previousEnabledAt;
                    settings.FloorManagerEmail = previousFloorManagerEmail;
                }
                else
                {
                    cleanup.BlockageEmailSettings.Remove(settings);
                }

                await cleanup.SaveChangesAsync();
            }
        }
    }

    [Fact]
    public async Task CheckWarehouse_UsesStrictThresholdRule_UnderAtAndOverBoundary()
    {
        var fixedNow = new DateTimeOffset(
            2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        var timeProvider = new FixedTimeProvider(fixedNow);

        int thresholdMinutes;

        await using (var db = fixture.CreateContext())
        {
            var warehouse = await db.Warehouses
                .SingleAsync(x => x.Id == 1);

            thresholdMinutes = warehouse.OrderBlockageThresholdMinutes;

            Assert.True(thresholdMinutes > 0);

            db.Clients.AddRange(
                new Client { Id = 705, Name = "Under threshold client" },
                new Client { Id = 706, Name = "At threshold client" },
                new Client { Id = 707, Name = "Over threshold client" });

            db.Orders.AddRange(
                new Order
                {
                    Id = 705,
                    ClientId = 705,
                    ShipToClientId = 705,
                    BillToClientId = 705,
                    WarehouseId = 1,
                    Reference = "BLOCK-ORDER-705",
                    OrderStatus = "Pending",
                    StatusChangedAt = fixedNow
                        .AddMinutes(-thresholdMinutes)
                        .AddSeconds(1),
                    OrderDate = new DateOnly(2026, 12, 10),
                    RequestDate = new DateOnly(2026, 12, 10)
                },
                new Order
                {
                    Id = 706,
                    ClientId = 706,
                    ShipToClientId = 706,
                    BillToClientId = 706,
                    WarehouseId = 1,
                    Reference = "BLOCK-ORDER-706",
                    OrderStatus = "Pending",
                    StatusChangedAt = fixedNow.AddMinutes(-thresholdMinutes),
                    OrderDate = new DateOnly(2026, 12, 10),
                    RequestDate = new DateOnly(2026, 12, 10)
                },
                new Order
                {
                    Id = 707,
                    ClientId = 707,
                    ShipToClientId = 707,
                    BillToClientId = 707,
                    WarehouseId = 1,
                    Reference = "BLOCK-ORDER-707",
                    OrderStatus = "Pending",
                    StatusChangedAt = fixedNow
                        .AddMinutes(-thresholdMinutes)
                        .AddSeconds(-1),
                    OrderDate = new DateOnly(2026, 12, 10),
                    RequestDate = new DateOnly(2026, 12, 10)
                });

            await db.SaveChangesAsync();
        }

        var emailService = new RecordingEmailService();

        await using (var db = fixture.CreateContext())
        {
            var service = new BlockageDetectionService(
                db,
                emailService,
                NullLogger<BlockageDetectionService>.Instance,
                timeProvider);

            await service.CheckWarehouseAsync(1, CancellationToken.None);
        }

        await using (var verification = fixture.CreateContext())
        {
            Assert.False(await verification.BlockageNotifications
                .AnyAsync(x => x.ProcessType == "Order" && x.ProcessId == 705));

            Assert.False(await verification.BlockageNotifications
                .AnyAsync(x => x.ProcessType == "Order" && x.ProcessId == 706));

            Assert.True(await verification.BlockageNotifications
                .AnyAsync(x => x.ProcessType == "Order" && x.ProcessId == 707));
        }

        Assert.Empty(emailService.SentEmails);
    }

    [Fact]
    public async Task CheckWarehouse_DetectsBlockagesIndependentlyAcrossWarehouses()
    {
        int thresholdMinutes;

        await using (var db = fixture.CreateContext())
        {
            var firstWarehouse = await db.Warehouses
                .SingleAsync(x => x.Id == 1);

            thresholdMinutes = firstWarehouse.OrderBlockageThresholdMinutes;

            Assert.True(thresholdMinutes > 0);

            db.Warehouses.Add(new Warehouse
            {
                Id = 2,
                Code = "CI-WH-2",
                Name = "Second CI warehouse",
                OrderBlockageThresholdMinutes = thresholdMinutes
            });

            db.Clients.AddRange(
                new Client { Id = 708, Name = "Warehouse one client" },
                new Client { Id = 709, Name = "Warehouse two client" });

            var oldTime = DateTimeOffset.UtcNow
                .AddMinutes(-(thresholdMinutes + 10));

            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            db.Orders.AddRange(
                new Order
                {
                    Id = 708,
                    ClientId = 708,
                    ShipToClientId = 708,
                    BillToClientId = 708,
                    WarehouseId = 1,
                    Reference = "BLOCK-ORDER-708",
                    OrderStatus = "Pending",
                    StatusChangedAt = oldTime,
                    OrderDate = today,
                    RequestDate = today
                },
                new Order
                {
                    Id = 709,
                    ClientId = 709,
                    ShipToClientId = 709,
                    BillToClientId = 709,
                    WarehouseId = 2,
                    Reference = "BLOCK-ORDER-709",
                    OrderStatus = "Pending",
                    StatusChangedAt = oldTime,
                    OrderDate = today,
                    RequestDate = today
                });

            await db.SaveChangesAsync();
        }

        var emailService = new RecordingEmailService();

        await using (var db = fixture.CreateContext())
        {
            var service = new BlockageDetectionService(
                db,
                emailService,
                NullLogger<BlockageDetectionService>.Instance);

            await service.CheckWarehouseAsync(1, CancellationToken.None);
            await service.CheckWarehouseAsync(2, CancellationToken.None);
        }

        await using (var verification = fixture.CreateContext())
        {
            var notifications = await verification.BlockageNotifications
                .AsNoTracking()
                .Where(x => x.ProcessId == 708 || x.ProcessId == 709)
                .OrderBy(x => x.WarehouseId)
                .ToListAsync();

            Assert.Equal(2, notifications.Count);

            Assert.Collection(
                notifications,
                first =>
                {
                    Assert.Equal(1, first.WarehouseId);
                    Assert.Equal(708, first.ProcessId);
                },
                second =>
                {
                    Assert.Equal(2, second.WarehouseId);
                    Assert.Equal(709, second.ProcessId);
                });
        }

        Assert.Empty(emailService.SentEmails);
    }

    private async Task<int> GetNotificationIdAsync(int processId)
    {
        await using var db = fixture.CreateContext();

        return await db.BlockageNotifications
            .Where(x => x.ProcessType == "Order" && x.ProcessId == processId)
            .Select(x => x.Id)
            .SingleAsync();
    }

    [Fact]
    public async Task CheckWarehouse_RecentPendingOrder_IsNotRegistered()
    {
        await using (var db = fixture.CreateContext())
        {
            db.Clients.Add(new Client
            {
                Id = 702,
                Name = "Recent blockage test client"
            });

            db.Orders.Add(new Order
            {
                Id = 702,
                ClientId = 702,
                ShipToClientId = 702,
                BillToClientId = 702,
                WarehouseId = 1,
                Reference = "BLOCK-ORDER-702",
                OrderStatus = "Pending",
                StatusChangedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
                RequestDate = DateOnly.FromDateTime(DateTime.UtcNow)
            });

            await db.SaveChangesAsync();
        }

        var emailService = new RecordingEmailService();

        await using (var db = fixture.CreateContext())
        {
            var service = new BlockageDetectionService(
                db,
                emailService,
                NullLogger<BlockageDetectionService>.Instance);

            await service.CheckWarehouseAsync(1, CancellationToken.None);
        }

        await using (var verification = fixture.CreateContext())
        {
            Assert.False(await verification.BlockageNotifications
                .AnyAsync(x => x.ProcessType == "Order" && x.ProcessId == 702));
        }

        Assert.Empty(emailService.SentEmails);
    }

    [Fact]
    public async Task CheckWarehouse_ShippedOrder_IsNotRegistered()
    {
        await using (var db = fixture.CreateContext())
        {
            db.Clients.Add(new Client
            {
                Id = 703,
                Name = "Shipped test client"
            });

            db.Orders.Add(new Order
            {
                Id = 703,
                ClientId = 703,
                ShipToClientId = 703,
                BillToClientId = 703,
                WarehouseId = 1,
                Reference = "BLOCK-ORDER-703",
                OrderStatus = "Shipped",
                StatusChangedAt = DateTimeOffset.UtcNow.AddMinutes(-30),
                OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
                RequestDate = DateOnly.FromDateTime(DateTime.UtcNow)
            });

            await db.SaveChangesAsync();
        }

        var emailService = new RecordingEmailService();

        await using (var db = fixture.CreateContext())
        {
            var service = new BlockageDetectionService(
                db,
                emailService,
                NullLogger<BlockageDetectionService>.Instance);

            await service.CheckWarehouseAsync(1, CancellationToken.None);
        }

        await using (var verification = fixture.CreateContext())
        {
            Assert.False(await verification.BlockageNotifications
                .AnyAsync(x => x.ProcessType == "Order" && x.ProcessId == 703));
        }

        Assert.Empty(emailService.SentEmails);
    }
}
