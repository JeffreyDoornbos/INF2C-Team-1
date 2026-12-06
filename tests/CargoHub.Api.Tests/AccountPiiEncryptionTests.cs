
using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

public sealed class AccountPiiDatabaseFactAttribute : FactAttribute
{
    public AccountPiiDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("GDPR_TEST_CONNECTION")))
        {
            Skip = "GDPR test database is not configured.";
        }
    }
}

public sealed class AccountPiiEncryptionTests
{
    private static EmailLookupHashService CreateHashService()
    {
        return new EmailLookupHashService(
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    private static PiiEncryptionService CreateEncryptionService()
    {
        return new PiiEncryptionService(new PiiEncryptionOptions
        {
            ActiveKeyId = "account-test",
            Keys = new Dictionary<string, string>
            {
                ["account-test"] = Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(32))
            }
        });
    }

    [Fact]
    public void EmailHash_IsDeterministicAndCaseInsensitive()
    {
        var service = CreateHashService();

        string first = service.ComputeHash("emma@example.invalid");
        string second = service.ComputeHash("EMMA@EXAMPLE.INVALID");
        string third = service.ComputeHash(" emma@example.invalid ");

        Assert.Equal(first, second);
        Assert.Equal(first, third);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void EmailHash_DifferentEmailsProduceDifferentHashes()
    {
        var service = CreateHashService();

        string first = service.ComputeHash("emma@example.invalid");
        string second = service.ComputeHash("noah@example.invalid");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void EmailHash_DifferentKeysProduceDifferentHashes()
    {
        var firstService = CreateHashService();
        var secondService = CreateHashService();

        const string email = "emma@example.invalid";

        Assert.NotEqual(
            firstService.ComputeHash(email),
            secondService.ComputeHash(email));
    }

    [AccountPiiDatabaseFact]
    public async Task AccountPersonalData_IsEncryptedAndEmailRemainsUnique()
    {
        string connectionString =
            Environment.GetEnvironmentVariable("GDPR_TEST_CONNECTION")
            ?? throw new InvalidOperationException(
                "GDPR test database is not configured.");

        var settings = new NpgsqlConnectionStringBuilder(connectionString);

        if (settings.Host != "127.0.0.1" ||
            settings.Port != 55433 ||
            settings.Database != "cargohub_gdpr_test" ||
            settings.Username != "gdpr_test")
        {
            throw new InvalidOperationException(
                "Account encryption tests require the dedicated GDPR test server.");
        }

        settings.Pooling = false;

        string databaseName =
            "cargohub_gdpr_account_" + Guid.NewGuid().ToString("N");

        string adminConnection = settings.ConnectionString;

        var testSettings = new NpgsqlConnectionStringBuilder(adminConnection)
        {
            Database = databaseName
        };

        // Create an isolated database for this test.
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();

        await using (var createCommand = new NpgsqlCommand(
            $"CREATE DATABASE \"{databaseName}\"", admin))
        {
            await createCommand.ExecuteNonQueryAsync();
        }

        try
        {
            var encryptionService = CreateEncryptionService();
            var hashService = CreateHashService();

            var options = new DbContextOptionsBuilder<CargoHubDbContext>()
                .UseNpgsql(testSettings.ConnectionString)
                .Options;

            // Apply the actual project migrations.
            await using (var schema = new CargoHubDbContext(options))
            {
                await schema.Database.MigrateAsync();
            }

            const string originalName = "GDPR Test Account";
            const string originalEmail = "emma@example.invalid";

            int accountId;

            // Create an account with encryption enabled.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var account = new Account
                {
                    Name = originalName,
                    Email = originalEmail,
                    Role = "user",
                    IsActive = true
                };

                db.Accounts.Add(account);
                await db.SaveChangesAsync();

                accountId = account.Id;

                Assert.Equal(
                    hashService.ComputeHash(originalEmail),
                    account.EmailLookupHash);
            }

            // Inspect raw PostgreSQL values without EF Core converters.
            await using (var rawConnection = new NpgsqlConnection(
                testSettings.ConnectionString))
            {
                await rawConnection.OpenAsync();

                const string sql = """
                    SELECT name, email, email_lookup_hash, role
                    FROM public.account
                    WHERE id = @id
                    """;

                await using var command = new NpgsqlCommand(
                    sql, rawConnection);

                command.Parameters.AddWithValue("id", accountId);

                await using var reader =
                    await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());

                string storedName = reader.GetString(0);
                string storedEmail = reader.GetString(1);
                string storedHash = reader.GetString(2);

                Assert.NotEqual(originalName, storedName);
                Assert.NotEqual(originalEmail, storedEmail);

                Assert.StartsWith("v1:account-test:", storedName);
                Assert.StartsWith("v1:account-test:", storedEmail);

                Assert.Equal(
                    originalName,
                    encryptionService.Decrypt(storedName, "account.name"));

                Assert.Equal(
                    originalEmail,
                    encryptionService.Decrypt(storedEmail, "account.email"));

                Assert.Equal(
                    hashService.ComputeHash(originalEmail),
                    storedHash);

                Assert.Equal("user", reader.GetString(3));
            }

            // Verify automatic decryption through EF Core.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var account = await db.Accounts
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == accountId);

                Assert.Equal(originalName, account.Name);
                Assert.Equal(originalEmail, account.Email);
                Assert.Equal("user", account.Role);
                Assert.True(account.IsActive);
            }

            // The same email must not be accepted twice.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                db.Accounts.Add(new Account
                {
                    Name = "Duplicate Account",
                    Email = originalEmail,
                    Role = "user"
                });

                var exception = await Assert.ThrowsAsync<DbUpdateException>(
                    () => db.SaveChangesAsync());

                var postgresException =
                    Assert.IsType<PostgresException>(
                        exception.InnerException);

                Assert.Equal(
                    PostgresErrorCodes.UniqueViolation,
                    postgresException.SqlState);

                Assert.Equal(
                    "IX_account_email_lookup_hash",
                    postgresException.ConstraintName);
            }

            // Changing an email must also update the lookup hash.
            const string updatedEmail = "updated@example.invalid";

            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var account = await db.Accounts.SingleAsync(
                    x => x.Id == accountId);

                account.Email = updatedEmail;

                await db.SaveChangesAsync();

                Assert.Equal(
                    hashService.ComputeHash(updatedEmail),
                    account.EmailLookupHash);
            }

            // Verify that the updated email and hash were persisted.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var account = await db.Accounts
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == accountId);

                Assert.Equal(updatedEmail, account.Email);

                Assert.Equal(
                    hashService.ComputeHash(updatedEmail),
                    account.EmailLookupHash);

                Assert.Equal(originalName, account.Name);
                Assert.Equal("user", account.Role);

                Assert.Equal(1, await db.Accounts.CountAsync());
            }
        }
        finally
        {
            // Remove only the temporary database created by this test.
            await using var dropCommand = new NpgsqlCommand(
                $"DROP DATABASE \"{databaseName}\" WITH (FORCE)", admin);

            await dropCommand.ExecuteNonQueryAsync();
        }
    }
}
