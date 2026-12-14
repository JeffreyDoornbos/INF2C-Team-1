using CargoHub.Api.Data;
using CargoHub.Api.Configuration;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Security.Cryptography;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>Bewijst dat oude writes blijven werken tijdens blue-green en het nieuwe e-mailveld versleuteld blijft.</summary>
[Collection("PostgreSQL API")]
public sealed class Fr7RolloutCompatibilityTests(PostgresFixture fixture)
{
    /// <summary>Een oude insert zonder de nieuwe kolom slaagt; statuswijzigingen zetten de klok door, gewone edits niet.</summary>
    [Theory]
    [InlineData("transfer", "transfer_status", "Scheduled", "Processed", 980041)]
    [InlineData("shipment", "shipment_status", "Scheduled", "Delivered", 980042)]
    [InlineData("order", "order_status", "Pending", "Shipped", 980043)]
    public async Task OldWriter_UsesDefaultAndStatusTrigger(string table, string statusColumn, string original, string next, int id)
    {
        await using var db = fixture.CreateContext();
        if (table == "order")
        {
            db.Clients.Add(new CargoHub.Api.Domain.Client { Id = 980044, Name = "Compatibility client" });
            await db.SaveChangesAsync();
        }
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        // Static allowlisted schema identifiers supplied only by InlineData, never user input.
        var columns = table switch
        {
            "transfer" => "from_location_id,to_location_id",
            "shipment" => "shipment_date,shipment_type,carrier_name,shipping_method,payment_type",
            _ => "client_id,order_date,request_date,customer_po_number,warehouse_id,ship_to_client_id,bill_to_client_id"
        };
        var values = table switch
        {
            "transfer" => "1,2",
            "shipment" => "now(),'I','','',''",
            _ => "980044,CURRENT_DATE,CURRENT_DATE,'',1,980044,980044"
        };
        await using var insert = new NpgsqlCommand($"INSERT INTO public.\"{table}\"(id,reference,{statusColumn},created_at,updated_at,{columns}) VALUES (@id,'compatibility',@status,now(),now(),{values}) RETURNING status_changed_at", connection);
        insert.Parameters.AddWithValue("id", id); insert.Parameters.AddWithValue("status", original);
        try
        {
            var initial = (DateTime)(await insert.ExecuteScalarAsync())!;
            async Task<DateTime> Update(string assignment)
            {
                await using var command = new NpgsqlCommand($"UPDATE public.\"{table}\" SET {assignment} WHERE id={id} RETURNING status_changed_at", connection);
                return (DateTime)(await command.ExecuteScalarAsync())!;
            }
            Assert.Equal(initial, await Update("reference='ordinary edit',updated_at=now()"));
            var changed = await Update($"{statusColumn}='{next}',updated_at=now()");
            Assert.True(changed > initial);
            Assert.Equal(changed, await Update("reference='second edit',updated_at=now()"));
            // New writers' explicitly supplied timestamps must not be overwritten by the compatibility trigger.
            var explicitTime = await Update($"{statusColumn}='{original}',status_changed_at='2026-01-02T03:04:05Z'");
            Assert.Equal(new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc), explicitTime);
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand($"DELETE FROM public.\"{table}\" WHERE id={id}",connection);
            await cleanup.ExecuteNonQueryAsync();
            if (table == "order") await db.Clients.Where(x => x.Id == 980044).ExecuteDeleteAsync();
        }
    }

    /// <summary>Controleert converter, bestaande plaintext-migratie, DB-constraint en startup-validatie voor floormanager-e-mail.</summary>
    [Fact]
    public async Task FloorManagerEmail_IsMigratedEncryptedAndProtected()
    {
        var isolated = new PostgresFixture();
        await isolated.InitializeAsync();
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(isolated.ConnectionString);
            var approved = new PiiMigrationTarget(settings.Host!, settings.Port, settings.Database!, settings.Username!);
            var encryption = new PiiEncryptionService(new PiiEncryptionOptions { ActiveKeyId="fr7", Keys=new() { ["fr7"]=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) } });
            var hash = new EmailLookupHashService(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            await using (var plain = isolated.CreateContext())
            {
                (await plain.BlockageEmailSettings.SingleAsync()).FloorManagerEmail="legacy-floor@example.invalid";
                await plain.SaveChangesAsync();
            }
            await new PiiMigrationService(encryption,hash,approved).MigrateAsync(isolated.ConnectionString,dryRun:false);
            await new PiiDatabaseProtectionService(encryption,hash,approved).EnableProtectionAsync(isolated.ConnectionString);
            await using var encrypted = new CargoHubDbContext(new DbContextOptionsBuilder<CargoHubDbContext>().UseNpgsql(isolated.ConnectionString).Options,encryption,hash);
            var row = await encrypted.BlockageEmailSettings.SingleAsync();
            Assert.Equal("legacy-floor@example.invalid",row.FloorManagerEmail);
            row.FloorManagerEmail="new-floor@example.invalid";
            await encrypted.SaveChangesAsync();
            await using var connection = new NpgsqlConnection(isolated.ConnectionString);await connection.OpenAsync();
            await using var raw = new NpgsqlCommand("SELECT floor_manager_email FROM blockage_email_settings WHERE id=1",connection);
            var stored=(string)(await raw.ExecuteScalarAsync())!;
            Assert.StartsWith("v1:",stored);Assert.DoesNotContain("new-floor",stored);
            Assert.Equal("new-floor@example.invalid",encryption.Decrypt(stored,"blockage_email_settings.floor_manager_email"));
            await using var bad = new NpgsqlCommand("UPDATE blockage_email_settings SET floor_manager_email='plaintext@example.invalid' WHERE id=1",connection);
            var error=await Assert.ThrowsAsync<PostgresException>(()=>bad.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation,error.SqlState);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Encryption:Enabled"]="true",["ConnectionStrings:CargoHub"]=isolated.ConnectionString }).Build();
            await PiiStartupValidator.ValidateAsync(config);
        }
        finally { await isolated.DisposeAsync(); }
    }
    /// <summary>Upgradet een al beveiligde database van 31 naar 32 PII-constraints, zoals op de VPS.</summary>
    [Fact]
    public async Task ExistingProtectedSchema_ProtectsNewNullableEmailDuringUpgrade()
    {
        var isolated = new PostgresFixture();
        await isolated.InitializeAsync();
        try
        {
            await using var db = isolated.CreateContext();
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261210103521_AddBlockageEmailClaim");
            var settings = new NpgsqlConnectionStringBuilder(isolated.ConnectionString);
            var target = new PiiMigrationTarget(settings.Host!,settings.Port,settings.Database!,settings.Username!);
            var crypto = new PiiEncryptionService(new PiiEncryptionOptions { ActiveKeyId="upgrade",Keys=new() { ["upgrade"]=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) } });
            var hash = new EmailLookupHashService(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            await new PiiMigrationService(crypto,hash,target).MigrateAsync(isolated.ConnectionString,dryRun:false);
            await new PiiDatabaseProtectionService(crypto,hash,target).EnableProtectionAsync(isolated.ConnectionString);
            await migrator.MigrateAsync();
            await using var connection=new NpgsqlConnection(isolated.ConnectionString);await connection.OpenAsync();
            await using var count=new NpgsqlCommand("SELECT count(*) FROM pg_constraint WHERE left(conname,7)='ck_pii_' AND convalidated",connection);
            Assert.Equal(32L,await count.ExecuteScalarAsync());
            await using var bad=new NpgsqlCommand("UPDATE blockage_email_settings SET floor_manager_email='plaintext@example.invalid' WHERE id=1",connection);
            var error=await Assert.ThrowsAsync<PostgresException>(()=>bad.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation,error.SqlState);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Encryption:Enabled"]="true",["ConnectionStrings:CargoHub"]=isolated.ConnectionString }).Build();
            await PiiStartupValidator.ValidateAsync(config);
        }
        finally { await isolated.DisposeAsync(); }
    }

}
