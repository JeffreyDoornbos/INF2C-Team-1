
using System.Security.Cryptography;
using System.Text.Json;
using CargoHub.Api.Configuration;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

public sealed class AccountPiiCommitTests
{
    [PiiMigrationFact]
    public async Task LegacyAccount_CanBeMigratedAndReadWithEncryption()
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

        // Create a separate temporary database.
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
                    ActiveKeyId = "account-commit-test",
                    Keys = new Dictionary<string, string>
                    {
                        ["account-commit-test"] =
                            Convert.ToBase64String(
                                RandomNumberGenerator.GetBytes(32))
                    }
                });

            var hashService = new EmailLookupHashService(
                Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(32)));

            const string originalName = "Legacy GDPR Account";
            const string originalEmail = "legacy@example.invalid";

            string originalKeyHash = Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32))
                .ToLowerInvariant();

            int accountId;
            int apiKeyId;
            DateTimeOffset originalCreatedAt;

            // Create a legacy account without encryption.
            await using (var db = new CargoHubDbContext(options))
            {
                await db.Database.MigrateAsync();

                var account = new Account
                {
                    Name = originalName,
                    Email = originalEmail,
                    Role = "admin",
                    IsActive = true
                };

                var apiKey = new ApiKey
                {
                    App = "gdpr-test",
                    KeyHash = originalKeyHash,
                    EndpointAccess = JsonDocument.Parse(
                        """{"*":{"*":true}}""")
                };

                account.ApiKeys.Add(apiKey);

                db.Accounts.Add(account);

                await db.SaveChangesAsync();

                accountId = account.Id;
                apiKeyId = apiKey.Id;

                Assert.Null(account.EmailLookupHash);

                var storedAccount = await db.Accounts
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == accountId);

                originalCreatedAt = storedAccount.CreatedAt;
            }

            var migrationService = new PiiMigrationService(
                encryptionService, hashService);

            // Execute and commit the actual migration.
            var result = await migrationService.MigrateAsync(
                testSettings.ConnectionString,
                dryRun: false);

            Assert.False(result.DryRun);
            Assert.Equal(1, result.ProcessedRows);
            Assert.Equal(1, result.ChangedRows);
            Assert.Equal(2, result.EncryptedFields);
            Assert.Equal(0, result.SkippedFields);

            string storedName;
            string storedEmail;
            string storedHash;

            // Verify raw PostgreSQL values.
            await using (var connection = new NpgsqlConnection(
                testSettings.ConnectionString))
            {
                await connection.OpenAsync();

                const string sql = """
                    SELECT name, email, email_lookup_hash
                    FROM public.account
                    WHERE id = @id
                    """;

                await using var command = new NpgsqlCommand(
                    sql, connection);

                command.Parameters.AddWithValue("id", accountId);

                await using var reader =
                    await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());

                storedName = reader.GetString(0);
                storedEmail = reader.GetString(1);
                storedHash = reader.GetString(2);

                Assert.NotEqual(originalName, storedName);
                Assert.NotEqual(originalEmail, storedEmail);

                Assert.StartsWith(
                    "v1:account-commit-test:", storedName);

                Assert.StartsWith(
                    "v1:account-commit-test:", storedEmail);

                Assert.Equal(
                    hashService.ComputeHash(originalEmail),
                    storedHash);
            }

            // Verify automatic EF Core decryption.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var account = await db.Accounts
                    .AsNoTracking()
                    .Include(x => x.ApiKeys)
                    .SingleAsync(x => x.Id == accountId);

                Assert.Equal(accountId, account.Id);
                Assert.Equal(originalName, account.Name);
                Assert.Equal(originalEmail, account.Email);
                Assert.Equal("admin", account.Role);
                Assert.True(account.IsActive);
                Assert.Equal(originalCreatedAt, account.CreatedAt);
                Assert.Equal(storedHash, account.EmailLookupHash);

                var apiKey = Assert.Single(account.ApiKeys);

                Assert.Equal(apiKeyId, apiKey.Id);
                Assert.Equal(accountId, apiKey.AccountId);
                Assert.Equal(originalKeyHash, apiKey.KeyHash);
                Assert.Equal("gdpr-test", apiKey.App);

                Assert.True(
                    apiKey.EndpointAccess.RootElement
                        .GetProperty("*")
                        .GetProperty("*")
                        .GetBoolean());

                Assert.Equal(1, await db.Accounts.CountAsync());
                Assert.Equal(1, await db.ApiKeys.CountAsync());
            }

            // Repeating migration must not encrypt the account again.
            var secondResult = await migrationService.MigrateAsync(
                testSettings.ConnectionString,
                dryRun: false);

            Assert.Equal(1, secondResult.ProcessedRows);
            Assert.Equal(0, secondResult.ChangedRows);
            Assert.Equal(0, secondResult.EncryptedFields);
            Assert.Equal(2, secondResult.SkippedFields);

            // Verify ciphertext and hash remain unchanged.
            await using (var connection = new NpgsqlConnection(
                testSettings.ConnectionString))
            {
                await connection.OpenAsync();

                const string sql = """
                    SELECT name, email, email_lookup_hash
                    FROM public.account
                    WHERE id = @id
                    """;

                await using var command = new NpgsqlCommand(
                    sql, connection);

                command.Parameters.AddWithValue("id", accountId);

                await using var reader =
                    await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());
                Assert.Equal(storedName, reader.GetString(0));
                Assert.Equal(storedEmail, reader.GetString(1));
                Assert.Equal(storedHash, reader.GetString(2));
            }
        }
        finally
        {
            // Remove only the database created by this test.
            await using var command = new NpgsqlCommand(
                $"DROP DATABASE \"{databaseName}\" WITH (FORCE)",
                admin);

            await command.ExecuteNonQueryAsync();
        }
    }
}
