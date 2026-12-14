using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using CargoHub.Api.Domain;
using CargoHub.Api.Data.Converters;
using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CargoHub.Api.Data;

public sealed class CargoHubDbContext(
    DbContextOptions<CargoHubDbContext> options,
    IPiiEncryptionService? encryptionService = null,
    EmailLookupHashService? emailLookupHashService = null)
    : DbContext(options)
{
    internal IPiiEncryptionService? EncryptionService
        => encryptionService;

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        optionsBuilder.ReplaceService<
            IModelCacheKeyFactory,
            PiiModelCacheKeyFactory>();
    }

    // DbSet properties provide database access for each domain entity
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<BlockageNotification> BlockageNotifications => Set<BlockageNotification>();
    public DbSet<BlockageEmailSettings> BlockageEmailSettings => Set<BlockageEmailSettings>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<TransferItem> TransferItems => Set<TransferItem>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentItem> ShipmentItems => Set<ShipmentItem>();
    public DbSet<Inventory> Inventories => Set<Inventory>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<ItemGroup> ItemGroups => Set<ItemGroup>();
    public DbSet<ItemLine> ItemLines => Set<ItemLine>();
    public DbSet<ItemType> ItemTypes => Set<ItemType>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    // NFR-5: Calculate email lookup hashes before saving accounts.
    private void PrepareAccountPersonalData()
    {
        ChangeTracker.DetectChanges();

        var accountEntries = ChangeTracker.Entries<Account>()
            .Where(entry => entry.State == EntityState.Added || entry.State == EntityState.Modified)
            .ToList();

        foreach (var entry in accountEntries)
        {
            var account = entry.Entity;

            if (encryptionService is null)
            {
                if (account.EmailLookupHash is not null)
                {
                    throw new InvalidOperationException(
                        "Encrypted accounts cannot be modified without encryption.");
                }

                continue;
            }

            if (emailLookupHashService is null)
            {
                throw new InvalidOperationException(
                    "Email lookup hash service is required.");
            }

            if (string.IsNullOrWhiteSpace(account.Name) || account.Name.Length > 120)
            {
                throw new InvalidOperationException("Invalid account name.");
            }

            string normalizedEmail = EmailLookupHashService.Normalize(account.Email);

            if (normalizedEmail.Length > 254 || !new EmailAddressAttribute().IsValid(normalizedEmail))
            {
                throw new InvalidOperationException("Invalid account email.");
            }

            if (!string.Equals(account.Email, normalizedEmail, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Account email must be normalized.");
            }

            account.EmailLookupHash = emailLookupHashService.ComputeHash(normalizedEmail);
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareAccountPersonalData();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareAccountPersonalData();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }


    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>().ToTable("account", table =>
        {
            table.HasCheckConstraint("ck_account_role", "role IN ('root', 'admin', 'user')");
            table.HasCheckConstraint("ck_account_name",
                "(email_lookup_hash IS NULL AND length(trim(name)) BETWEEN 1 AND 120) OR (email_lookup_hash IS NOT NULL AND name LIKE 'v1:%')");
            table.HasCheckConstraint("ck_account_email",
                "(email_lookup_hash IS NULL AND email = lower(trim(email)) AND length(email) BETWEEN 1 AND 254) OR (email_lookup_hash IS NOT NULL AND email LIKE 'v1:%' AND email_lookup_hash ~ '^[0-9a-f]{64}$')");
        });
        model.Entity<Account>().Property(x => x.Name).HasColumnType("text").IsRequired();
        model.Entity<Account>().Property(x => x.Email).HasColumnType("text").IsRequired();
        model.Entity<Account>().Property(x => x.EmailLookupHash).HasMaxLength(64).IsRequired(false);
        model.Entity<Account>().Property(x => x.Role).HasMaxLength(16).IsRequired();
        model.Entity<Account>().HasIndex(x => x.Email).IsUnique().HasFilter("email_lookup_hash IS NULL");
        model.Entity<Account>().HasIndex(x => x.EmailLookupHash).IsUnique();
        model.Entity<ApiKey>().ToTable("api_key", table =>
            table.HasCheckConstraint("ck_api_key_access", "jsonb_typeof(endpoint_access) = 'object'"));
        model.Entity<ApiKey>().Property(x => x.KeyHash).HasMaxLength(64).IsRequired();
        model.Entity<ApiKey>().HasIndex(x => x.KeyHash).IsUnique();
        model.Entity<ApiKey>().Property(x => x.App).HasMaxLength(120).IsRequired();
        model.Entity<ApiKey>().Property(x => x.EndpointAccess)
            .HasConversion(value => value.RootElement.GetRawText(),
                value => System.Text.Json.JsonDocument.Parse(value, default(System.Text.Json.JsonDocumentOptions)))
            .HasColumnType("jsonb").IsRequired();
        model.Entity<ApiKey>().HasOne(x => x.Account).WithMany(x => x.ApiKeys).HasForeignKey(x => x.AccountId);
        model.Entity<Warehouse>().ToTable("warehouse");
        model.Entity<BlockageNotification>()
            .ToTable("blockage_notification");
        model.Entity<BlockageNotification>()
            .HasIndex(x => new { x.ProcessType, x.ProcessId, x.StatusChangedAt })
            .IsUnique();
        model.Entity<BlockageNotification>()
            .Property(x => x.ProcessType)
            .HasMaxLength(20)
            .IsRequired();
        model.Entity<BlockageNotification>()
            .Property(x => x.LastEmailError)
            .HasMaxLength(2000);

        model.Entity<BlockageNotification>()
            .Property(x => x.EmailClaimToken)
            .IsRequired(false);
        model.Entity<Warehouse>()
            .Property(w => w.BlockageCheckIntervalMinutes)
            .HasDefaultValue(15);
        model.Entity<BlockageEmailSettings>()
            .ToTable("blockage_email_settings");

        model.Entity<BlockageEmailSettings>()
            .Property(x => x.FloorManagerEmail)
            .HasColumnName("floor_manager_email")
            .HasColumnType("text")
            .IsRequired(false);
        model.Entity<Location>().ToTable("location");
        model.Entity<Supplier>().ToTable("supplier");
        model.Entity<ItemLine>().ToTable("item_line");
        model.Entity<ItemGroup>().ToTable("item_group");
        model.Entity<ItemType>().ToTable("item_type");
        model.Entity<Item>().ToTable("item");
        model.Entity<Inventory>().ToTable("inventory", table =>
        {
            table.HasCheckConstraint("ck_inventory_nonnegative",
                "quantity_on_hand >= 0 AND quantity_expected >= 0 AND quantity_ordered >= 0 AND quantity_allocated >= 0");
            table.HasCheckConstraint("ck_inventory_allocation_within_stock", "quantity_allocated <= quantity_on_hand");
        });
        model.Entity<Transfer>().ToTable("transfer", table =>
        {
            table.HasCheckConstraint("ck_transfer_different_locations", "from_location_id <> to_location_id");
            table.HasCheckConstraint("ck_transfer_status", "transfer_status IN ('Scheduled', 'Processed')");
        });
        model.Entity<TransferItem>().ToTable("transfer_item", table =>
            table.HasCheckConstraint("ck_transfer_item_positive_amount", "amount > 0"));

        model.Entity<Client>().ToTable("client");
        model.Entity<Order>().ToTable("order", table =>
            table.HasCheckConstraint("ck_order_status", "order_status IN ('Pending', 'Shipped')"));
        model.Entity<Shipment>().ToTable("shipment", table =>
            table.HasCheckConstraint("ck_shipment_status", "shipment_status IN ('Scheduled', 'Transit', 'Delivered')"));
        model.Entity<OrderItem>().ToTable("order_item", table =>
        {
            table.HasCheckConstraint("ck_order_item_positive_amount", "amount > 0");
            table.HasCheckConstraint("ck_order_item_nonnegative_price", "unit_price >= 0");
        });
        model.Entity<ShipmentItem>().ToTable("shipment_item", table =>
            table.HasCheckConstraint("ck_shipment_item_positive_amount", "amount > 0"));
        model.Entity<Order>().HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        model.Entity<Order>().HasOne<Client>().WithMany().HasForeignKey(x => x.ShipToClientId);
        model.Entity<Order>().HasOne<Client>().WithMany().HasForeignKey(x => x.BillToClientId);
        model.Entity<Order>().HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        // One shipment may reference one order; an order can have several shipments.
        model.Entity<Shipment>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId);
        model.Entity<OrderItem>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId);
        model.Entity<OrderItem>().HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId);
        model.Entity<OrderItem>().Property(x => x.UnitPrice).HasPrecision(18, 4);
        model.Entity<ShipmentItem>().HasOne<Shipment>().WithMany().HasForeignKey(x => x.ShipmentId);
        model.Entity<ShipmentItem>().HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId);

        model.Entity<Inventory>().HasKey(x => new { x.ItemId, x.LocationId });
        model.Entity<Location>().HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        model.Entity<Item>().HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
        model.Entity<Item>().HasOne<ItemLine>().WithMany().HasForeignKey(x => x.ItemLineId);
        model.Entity<Item>().HasOne<ItemGroup>().WithMany().HasForeignKey(x => x.ItemGroupId);
        model.Entity<Item>().HasOne<ItemType>().WithMany().HasForeignKey(x => x.ItemTypeId);
        model.Entity<Item>().Property(x => x.UnitWeight).HasPrecision(18, 6);
        model.Entity<Inventory>().HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId);
        model.Entity<Inventory>().HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId);
        model.Entity<Transfer>().HasOne<Location>().WithMany().HasForeignKey(x => x.FromLocationId);
        model.Entity<Transfer>().HasOne<Location>().WithMany().HasForeignKey(x => x.ToLocationId);
        model.Entity<Transfer>().Property(x => x.TransferStatus).HasDefaultValue("Scheduled");
        model.Entity<TransferItem>().HasIndex(x => new { x.TransferId, x.ItemId }).IsUnique();
        model.Entity<TransferItem>().HasOne<Transfer>().WithMany().HasForeignKey(x => x.TransferId);
        model.Entity<TransferItem>().HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId);

        // NFR-5: Configure PII encryption for selected properties.
        if (encryptionService is not null)
        {
            void Protect<TEntity>(string property, string field)
                where TEntity : class
            {
                model.Entity<TEntity>()
                    .Property<string>(property)
                    .HasConversion(
                        new PiiEncryptionConverter(encryptionService, field));
            }

            // Client personal data.
            Protect<Client>(nameof(Client.Name), "client.name");
            Protect<Client>(nameof(Client.Address), "client.address");
            Protect<Client>(nameof(Client.City), "client.city");
            Protect<Client>(nameof(Client.ZipCode), "client.zip_code");
            Protect<Client>(nameof(Client.Province), "client.province");
            Protect<Client>(nameof(Client.Country), "client.country");
            Protect<Client>(nameof(Client.ContactName), "client.contact_name");
            Protect<Client>(nameof(Client.ContactPhone), "client.contact_phone");
            Protect<Client>(nameof(Client.ContactEmail), "client.contact_email");

            // Supplier personal data.
            Protect<Supplier>(nameof(Supplier.Name), "supplier.name");
            Protect<Supplier>(nameof(Supplier.Address), "supplier.address");
            Protect<Supplier>(nameof(Supplier.City), "supplier.city");
            Protect<Supplier>(nameof(Supplier.ZipCode), "supplier.zip_code");
            Protect<Supplier>(nameof(Supplier.Province), "supplier.province");
            Protect<Supplier>(nameof(Supplier.Country), "supplier.country");
            Protect<Supplier>(nameof(Supplier.ContactName), "supplier.contact_name");
            Protect<Supplier>(nameof(Supplier.PhoneNumber), "supplier.phone_number");

            // Warehouse personal data.
            Protect<Warehouse>(nameof(Warehouse.Name), "warehouse.name");
            Protect<Warehouse>(nameof(Warehouse.Address), "warehouse.address");
            Protect<Warehouse>(nameof(Warehouse.City), "warehouse.city");
            Protect<Warehouse>(nameof(Warehouse.ZipCode), "warehouse.zip_code");
            Protect<Warehouse>(nameof(Warehouse.Province), "warehouse.province");
            Protect<Warehouse>(nameof(Warehouse.Country), "warehouse.country");
            Protect<Warehouse>(nameof(Warehouse.ContactName), "warehouse.contact_name");
            Protect<Warehouse>(nameof(Warehouse.ContactPhone), "warehouse.contact_phone");
            Protect<Warehouse>(nameof(Warehouse.ContactEmail), "warehouse.contact_email");

            Protect<BlockageEmailSettings>(nameof(CargoHub.Api.Domain.BlockageEmailSettings.FloorManagerEmail), "blockage_email_settings.floor_manager_email");

            // Other potentially personal data.
            Protect<Order>(nameof(Order.ShippingNotes), "order.shipping_notes");
            Protect<Shipment>(nameof(Shipment.CarrierName), "shipment.carrier_name");

            // Account personal data.
            Protect<Account>(nameof(Account.Name), "account.name");
            Protect<Account>(nameof(Account.Email), "account.email");
        }

        foreach (var entity in model.Model.GetEntityTypes())
        {
            // Conservative pilot policy: never cascade-delete referenced records.
            foreach (var foreignKey in entity.GetForeignKeys())
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;

            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
                if (property.Name is "CreatedAt" or "UpdatedAt")
                    property.SetDefaultValueSql("CURRENT_TIMESTAMP");
            }
        }
    }
}
