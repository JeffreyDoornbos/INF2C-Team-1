
using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Services.Security;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

// Prevent concurrent execution with existing migration tests
// because both test classes use the same migration database.
[CollectionDefinition("Account PII Migration", DisableParallelization = true)]
public sealed class AccountPiiMigrationCollection
{
}

[Collection("Account PII Migration")]
public sealed class AccountPiiMigrationTests
{
    private static string GetConnectionString()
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
                "Tests require the dedicated GDPR migration database.");
        }

        return connectionString;
    }

    private static PiiEncryptionService CreateEncryptionService()
    {
        return new PiiEncryptionService(new PiiEncryptionOptions
        {
            ActiveKeyId = "account-migration-test",
            Keys = new Dictionary<string, string>
            {
                ["account-migration-test"] = Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(32))
            }
        });
    }

    private static EmailLookupHashService CreateHashService()
    {
        return new EmailLookupHashService(
            Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(32)));
    }

    private static readonly string[] Tables =
    [
        "account",
        "api_key",
        "client",
        "supplier",
        "warehouse",
        "order",
        "shipment",
        "inventory",
        "item",
        "item_group",
        "item_line",
        "item_type",
        "location",
        "order_item",
        "shipment_item",
        "transfer",
        "transfer_item",
        "__EFMigrationsHistory"
    ];

    private static async Task<Dictionary<string, string>> SnapshotAsync(
        NpgsqlConnection connection)
    {
        var snapshot = new Dictionary<string, string>();

        foreach (string table in Tables)
        {
            string sql = $"""
                SELECT md5(COALESCE(
                    string_agg(
                        md5(row_to_json(t)::text),
                        '' ORDER BY md5(row_to_json(t)::text)
                    ), ''))
                FROM public."{table}" AS t
                """;

            await using var command = new NpgsqlCommand(sql, connection);

            snapshot[table] =
                (string)(await command.ExecuteScalarAsync())!;
        }

        return snapshot;
    }

    private static void AssertSnapshotsEqual(
        Dictionary<string, string> expected,
        Dictionary<string, string> actual)
    {
        Assert.Equal(expected.Count, actual.Count);

        foreach (var table in expected)
        {
            Assert.True(
                actual.TryGetValue(table.Key, out string? fingerprint) &&
                fingerprint == table.Value,
                $"Unexpected data change in table {table.Key}.");
        }
    }

    private static async Task<int> InsertTestAccountAsync(
        NpgsqlConnection connection)
    {
        // Use an explicit negative ID to avoid modifying the identity sequence.
        const string sql = """
            INSERT INTO public.account
                (id, name, email, role, is_active)
            VALUES
                (@id, @name, @email, 'user', true)
            RETURNING id
            """;

        int id = -RandomNumberGenerator.GetInt32(1, int.MaxValue);

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("name", "GDPR Legacy Account");
        command.Parameters.AddWithValue(
            "email", $"gdpr-{Guid.NewGuid():N}@example.invalid");

        return (int)(await command.ExecuteScalarAsync())!;
    }

    private static async Task DeleteTestAccountAsync(
        NpgsqlConnection connection,
        int id)
    {
        const string sql = """
            DELETE FROM public.account
            WHERE id = @id
            """;

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("id", id);

        await command.ExecuteNonQueryAsync();
    }

    private static async Task EnsureAccountTableEmptyAsync(
        NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM public.account", connection);

        long count = (long)(await command.ExecuteScalarAsync())!;

        if (count != 0)
        {
            throw new InvalidOperationException(
                "Account migration tests require an empty account table.");
        }
    }

    [PiiMigrationFact]
    public async Task LegacyAccount_DryRunIncludesAccountPersonalData()
    {
        string connectionString = GetConnectionString();

        var encryptionService = CreateEncryptionService();
        var hashService = CreateHashService();

        var migrationService = new PiiMigrationService(
            encryptionService, hashService);

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        await EnsureAccountTableEmptyAsync(connection);

        var originalSnapshot = await SnapshotAsync(connection);

        int accountId = await InsertTestAccountAsync(connection);

        try
        {
            var beforeMigration = await SnapshotAsync(connection);

            var result = await migrationService.MigrateAsync(
                connectionString, dryRun: true);

            Assert.True(result.DryRun);

            // Existing 11,317 business records plus one account.
            Assert.Equal(11318, result.ProcessedRows);

            // Existing 13,944 PII field positions plus name and email.
            Assert.Equal(
                13946,
                result.EncryptedFields +
                result.SkippedFields +
                result.NullFields);

            Assert.Equal(0, result.SkippedFields);
            Assert.True(result.EncryptedFields >= 2);

            // Dry run must not change any database records.
            var afterMigration = await SnapshotAsync(connection);

            AssertSnapshotsEqual(beforeMigration, afterMigration);
        }
        finally
        {
            await DeleteTestAccountAsync(connection, accountId);
        }

        var restoredSnapshot = await SnapshotAsync(connection);

        AssertSnapshotsEqual(originalSnapshot, restoredSnapshot);
    }

    [PiiMigrationFact]
    public async Task MigrationFailure_RollsBackAllChanges()
    {
        string connectionString = GetConnectionString();

        var encryptionService = CreateEncryptionService();
        var hashService = CreateHashService();

        var failingService =
            new FailingEncryptionService(encryptionService);

        var migrationService = new PiiMigrationService(
            failingService, hashService);

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        await EnsureAccountTableEmptyAsync(connection);

        var originalSnapshot = await SnapshotAsync(connection);

        int accountId = await InsertTestAccountAsync(connection);

        try
        {
            var beforeMigration = await SnapshotAsync(connection);

            // Fail during shipment encryption, after account,
            // client, supplier, warehouse and order processing.
            var exception =
                await Assert.ThrowsAsync<CryptographicException>(
                    () => migrationService.MigrateAsync(
                        connectionString, dryRun: false));

            Assert.Equal(
                "Simulated encryption failure.",
                exception.Message);

            Assert.True(failingService.FailureTriggered);

            // No changes may remain after the failed transaction.
            var afterMigration = await SnapshotAsync(connection);

            AssertSnapshotsEqual(beforeMigration, afterMigration);

            // Verify that the account remains unencrypted.
            await using var command = new NpgsqlCommand(
                """
                SELECT name, email_lookup_hash
                FROM public.account
                WHERE id = @id
                """,
                connection);

            command.Parameters.AddWithValue("id", accountId);

            await using var reader =
                await command.ExecuteReaderAsync();

            Assert.True(await reader.ReadAsync());
            Assert.Equal("GDPR Legacy Account", reader.GetString(0));
            Assert.True(reader.IsDBNull(1));
        }
        finally
        {
            await DeleteTestAccountAsync(connection, accountId);
        }

        var restoredSnapshot = await SnapshotAsync(connection);

        AssertSnapshotsEqual(originalSnapshot, restoredSnapshot);
    }

    // Deliberately fail late in the migration to test rollback.
    private sealed class FailingEncryptionService(
        IPiiEncryptionService inner)
        : IPiiEncryptionService
    {
        public bool FailureTriggered { get; private set; }

        public string? Encrypt(string? plaintext, string field)
        {
            if (field == "shipment.carrier_name" &&
                plaintext is not null)
            {
                FailureTriggered = true;

                throw new CryptographicException(
                    "Simulated encryption failure.");
            }

            return inner.Encrypt(plaintext, field);
        }

        public string? Decrypt(string? ciphertext, string field)
        {
            return inner.Decrypt(ciphertext, field);
        }
    }
}
