using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

[CollectionDefinition("PII Database Protection", DisableParallelization = true)]
public sealed class PiiDatabaseProtectionCollection
{
}

[Collection("PII Database Protection")]
public sealed class PiiDatabaseProtectionTests
{
    [PiiMigrationFact]
    public async Task DatabaseProtection_RejectsPlaintextAndAllowsEncryptedData()
    {
        string connectionString =
            Environment.GetEnvironmentVariable("GDPR_MIGRATION_CONNECTION")
            ?? throw new InvalidOperationException(
                "GDPR migration database is not configured.");

        var settings = new NpgsqlConnectionStringBuilder(connectionString);

        if (settings.Host != "127.0.0.1" ||
            settings.Port != 55433 ||
            settings.Database != "cargohub_import_test_gdpr" ||
            settings.Username != "gdpr_test")
        {
            throw new InvalidOperationException(
                "Tests require the dedicated GDPR test server.");
        }

        settings.Pooling = false;

        const string databaseName =
            "cargohub_gdpr_account_migration_test";

        var testSettings = new NpgsqlConnectionStringBuilder(
            settings.ConnectionString)
        {
            Database = databaseName
        };

        await using var admin =
            new NpgsqlConnection(settings.ConnectionString);

        await admin.OpenAsync();

        await using (var command = new NpgsqlCommand(
            $"CREATE DATABASE \"{databaseName}\"", admin))
        {
            await command.ExecuteNonQueryAsync();
        }

        try
        {
            var options = new DbContextOptionsBuilder<CargoHubDbContext>()
                .UseNpgsql(testSettings.ConnectionString)
                .Options;

            var encryptionService = new PiiEncryptionService(
                new PiiEncryptionOptions
                {
                    ActiveKeyId = "protection-test",
                    Keys = new Dictionary<string, string>
                    {
                        ["protection-test"] = Convert.ToBase64String(
                            RandomNumberGenerator.GetBytes(32))
                    }
                });

            var hashService = new EmailLookupHashService(
                Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(32)));

            var migrationService = new PiiMigrationService(
                encryptionService, hashService);

            var protectionService = new PiiDatabaseProtectionService(
                encryptionService, hashService);

            int accountId;

            // Create an existing plaintext account.
            await using (var db = new CargoHubDbContext(options))
            {
                await db.Database.MigrateAsync();

                var account = new Account
                {
                    Name = "Legacy GDPR Account",
                    Email = "legacy@example.invalid",
                    Role = "user"
                };

                db.Accounts.Add(account);
                await db.SaveChangesAsync();

                accountId = account.Id;
            }

            // Protection must not activate before data migration.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => protectionService.EnableProtectionAsync(
                    testSettings.ConnectionString));

            // Failed activation must not leave partial constraints.
            Assert.Equal(
                0L,
                await CountProtectionConstraintsAsync(
                    testSettings.ConnectionString));

            // Migrate existing personal data.
            var result = await migrationService.MigrateAsync(
                testSettings.ConnectionString,
                dryRun: false);

            Assert.Equal(2, result.EncryptedFields);

            // Activate database protection after migration.
            await protectionService.EnableProtectionAsync(
                testSettings.ConnectionString);

            // All 30 protected fields plus the account hash constraint.
            Assert.Equal(
                31L,
                await CountProtectionConstraintsAsync(
                    testSettings.ConnectionString));

            // Plaintext account names must be rejected.
            await AssertConstraintViolationAsync(
                testSettings.ConnectionString,
                """
                UPDATE public.account
                SET name = 'Plaintext account'
                WHERE id = @id
                """,
                accountId);

            // Plaintext account emails must be rejected.
            await AssertConstraintViolationAsync(
                testSettings.ConnectionString,
                """
                UPDATE public.account
                SET email = 'plaintext@example.invalid'
                WHERE id = @id
                """,
                accountId);

            // Missing email lookup hashes must be rejected.
            await AssertConstraintViolationAsync(
                testSettings.ConnectionString,
                """
                UPDATE public.account
                SET email_lookup_hash = NULL
                WHERE id = @id
                """,
                accountId);

            // Invalid email lookup hashes must be rejected.
            await AssertConstraintViolationAsync(
                testSettings.ConnectionString,
                """
                UPDATE public.account
                SET email_lookup_hash = 'invalid-hash'
                WHERE id = @id
                """,
                accountId);

            // Plaintext data in business entities must be rejected.
            await AssertConstraintViolationAsync(
                testSettings.ConnectionString,
                """
                INSERT INTO public.client
                    (id, name, address, city, zip_code, province,
                     country, contact_name, contact_phone, contact_email)
                VALUES
                    (@id, 'Plaintext client', 'Test address',
                     'Test city', '1234AB', 'Test province',
                     'NL', 'Test contact', '0123456789',
                     'client@example.invalid')
                """,
                900001);

            // New encrypted accounts must still be accepted.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                db.Accounts.Add(new Account
                {
                    Name = "Encrypted GDPR Account",
                    Email = "encrypted@example.invalid",
                    Role = "admin"
                });

                await db.SaveChangesAsync();

                var accounts = await db.Accounts
                    .AsNoTracking()
                    .OrderBy(x => x.Id)
                    .ToListAsync();

                Assert.Equal(2, accounts.Count);

                Assert.Equal(
                    "Legacy GDPR Account",
                    accounts[0].Name);

                Assert.Equal(
                    "Encrypted GDPR Account",
                    accounts[1].Name);

                Assert.Equal(
                    hashService.ComputeHash(accounts[1].Email),
                    accounts[1].EmailLookupHash);
            }

            // New encrypted client records must still be accepted.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                db.Clients.Add(new Client
                {
                    Id = 900001,
                    Name = "Encrypted Client",
                    Address = "Test address",
                    City = "Test city",
                    ZipCode = "1234AB",
                    Province = "Test province",
                    Country = "NL",
                    ContactName = "Test contact",
                    ContactPhone = "0123456789",
                    ContactEmail = "client@example.invalid"
                });

                await db.SaveChangesAsync();
            }

            // Confirm automatic decryption remains functional.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var client = await db.Clients
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == 900001);

                Assert.Equal("Encrypted Client", client.Name);
                Assert.Equal(
                    "client@example.invalid",
                    client.ContactEmail);
            }

            // Verify that protection canr be activated with a wrong HMAC key.
            var wrongHashService = new EmailLookupHashService(
                Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(32)));

            var wrongProtectionService =
                new PiiDatabaseProtectionService(
                    encryptionService, wrongHashService);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => wrongProtectionService.EnableProtectionAsync(
                    testSettings.ConnectionString));

            Assert.Equal(
                31L,
                await CountProtectionConstraintsAsync(
                    testSettings.ConnectionString));

            // Repeated activation must remain safe.
            await protectionService.EnableProtectionAsync(
                testSettings.ConnectionString);

            Assert.Equal(
                31L,
                await CountProtectionConstraintsAsync(
                    testSettings.ConnectionString));
        }
        finally
        {
            // Remove only the temporary database created by this test.
            await using var command = new NpgsqlCommand(
                $"DROP DATABASE \"{databaseName}\" WITH (FORCE)",
                admin);

            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<long> CountProtectionConstraintsAsync(
        string connectionString)
    {
        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        const string sql = """
            SELECT COUNT(*)
            FROM pg_constraint
            WHERE contype = 'c'
              AND left(conname, 7) = 'ck_pii_'
            """;

        await using var command =
            new NpgsqlCommand(sql, connection);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task AssertConstraintViolationAsync(
        string connectionString,
        string sql,
        int id)
    {
        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        await using var command =
            new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("id", id);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => command.ExecuteNonQueryAsync());

        Assert.Equal(
            PostgresErrorCodes.CheckViolation,
            exception.SqlState);
    }
}
