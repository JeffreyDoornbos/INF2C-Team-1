using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Services.Security;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

// Skip migration tests when the test database is not configured.
public sealed class PiiMigrationFactAttribute : FactAttribute
{
    public PiiMigrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable(
                "GDPR_MIGRATION_CONNECTION")))
        {
            Skip = "GDPR migration database is not configured.";
        }
    }
}

public class PiiMigrationTests
{
    private static readonly string[] Tables =
    [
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
        "account",
        "api_key",
        "__EFMigrationsHistory"
    ];

    private static string GetConnectionString()
    {
        string connection =
            Environment.GetEnvironmentVariable(
                "GDPR_MIGRATION_CONNECTION")
            ?? throw new InvalidOperationException(
                "Migration test connection is missing.");

        var settings =
            new NpgsqlConnectionStringBuilder(connection);

        // Only allow dedicated local migration database
        if (settings.Host != "127.0.0.1" ||
            settings.Port != 55433 ||
            settings.Database != "cargohub_import_test_gdpr" ||
            settings.Username != "gdpr_test")
        {
            throw new InvalidOperationException(
                "Invalid migration test database.");
        }

        return connection;
    }

    private static PiiEncryptionService CreateService()
    {
        var options = new PiiEncryptionOptions
        {
            ActiveKeyId = "migration-test",

            Keys = new Dictionary<string, string>
            {
                {
                    "migration-test",
                    Convert.ToBase64String(
                        RandomNumberGenerator.GetBytes(32))
                }
            }
        };

        return new PiiEncryptionService(options);
    }

    // Create a fingerprint of all table contents without exposing PII.
    private static async Task<
        Dictionary<string, TableSnapshot>> GetSnapshotAsync(
            string connectionString)
    {
        var result =
            new Dictionary<string, TableSnapshot>();

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        foreach (string table in Tables)
        {
            string sql = $"""
                SELECT COUNT(*),
                       md5(
                           COALESCE(
                               string_agg(
                                   md5(row_to_json(t)::text),
                                   ''
                                   ORDER BY md5(row_to_json(t)::text)
                               ),
                               ''
                           )
                       )
                FROM public."{table}" AS t
                """;

            await using var command =
                new NpgsqlCommand(sql, connection);

            await using var reader =
                await command.ExecuteReaderAsync();

            Assert.True(await reader.ReadAsync());

            result[table] = new TableSnapshot(
                reader.GetInt64(0),
                reader.GetString(1));
        }

        return result;
    }

    // Test 1: Verify that a dry run does not permanently change data.
    [PiiMigrationFact]
    public async Task DryRun_DoesNotChangeExistingData()
    {
        string connectionString = GetConnectionString();

        var encryptionService = CreateService();

        var migrationService =
            new PiiMigrationService(encryptionService);

        // Capture the original database contents.
        var before = await GetSnapshotAsync(
            connectionString);

        // Verify that the imported business dataset is present.
        long businessRecords = before
            .Where(x =>
                x.Key != "account" &&
                x.Key != "api_key" &&
                x.Key != "__EFMigrationsHistory")
            .Sum(x => x.Value.RowCount);

        Assert.Equal(80465L, businessRecords);

        Assert.Equal(0L, before["account"].RowCount);

        // Execute the migration and roll back alll updates.
        var result = await migrationService.MigrateAsync(
            connectionString,
            dryRun: true);

        Assert.True(result.DryRun);

        Assert.Equal(11317, result.ProcessedRows);

        Assert.True(result.ChangedRows > 0);
        Assert.True(result.EncryptedFields > 0);

        // Verify all selected field positions were processed.
        Assert.Equal(
            13944,
            result.EncryptedFields +
            result.SkippedFields +
            result.NullFields);

        // The imported dataset must still be plaintext.
        Assert.Equal(0, result.SkippedFields);

        // Capture the database contents after rollback.
        var after = await GetSnapshotAsync(
            connectionString);

        foreach (string table in Tables)
        {
            Assert.Equal(
                before[table].RowCount,
                after[table].RowCount);

            Assert.Equal(
                before[table].Fingerprint,
                after[table].Fingerprint);
        }
    }

    // Test 2: Prevent migration against an incorrect database.
    [Fact]
    public async Task Migration_RejectsIncorrectDatabase()
    {
        var encryptionService = CreateService();

        var migrationService =
            new PiiMigrationService(encryptionService);

        const string incorrectConnection =
            "Host=127.0.0.1;" +
            "Port=55432;" +
            "Database=cargohub;" +
            "Username=gdpr_test;";

        // The migration must reject this target before connecting.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrationService.MigrateAsync(
                incorrectConnection,
                dryRun: true));
    }

    // Test 3: Verify committed encryption and prevent double encryption.
    [PiiMigrationFact]
    public async Task Migration_EncryptsDataAndPreventsDoubleEncryption()
    {
        string connectionString = GetConnectionString();

        var encryptionService = CreateService();

        var migrationService =
            new PiiMigrationService(encryptionService);

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        // Capture the original database contents.
        var before = await GetSnapshotAsync(connectionString);

        // Keep original values in memory for test cleanup.
        var originalValues =
            new List<(
                string Table,
                int Id,
                string Column,
                string Value)>();

        var fields = new Dictionary<string, string[]>
        {
            ["client"] =
            [
                "name",
                "address",
                "city",
                "zip_code",
                "province",
                "country",
                "contact_name",
                "contact_phone",
                "contact_email"
            ],

            ["supplier"] =
            [
                "name",
                "address",
                "city",
                "zip_code",
                "province",
                "country",
                "contact_name",
                "phone_number"
            ],

            ["warehouse"] =
            [
                "name",
                "address",
                "city",
                "zip_code",
                "province",
                "country",
                "contact_name",
                "contact_phone",
                "contact_email"
            ],

            ["order"] =
            [
                "shipping_notes"
            ],

            ["shipment"] =
            [
                "carrier_name"
            ]
        };

        // Read all existing non-null PII values.
        foreach (var table in fields)
        {
            foreach (string column in table.Value)
            {
                string sql =
                    $"SELECT id, \"{column}\" " +
                    $"FROM public.\"{table.Key}\" " +
                    $"WHERE \"{column}\" IS NOT NULL";

                await using var command =
                    new NpgsqlCommand(sql, connection);

                await using var reader =
                    await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    string value = reader.GetString(1);

                    // Require a plaintext starting dataset.
                    Assert.False(
                        value.StartsWith(
                            "v1:",
                            StringComparison.Ordinal));

                    originalValues.Add((
                        table.Key,
                        reader.GetInt32(0),
                        column,
                        value
                    ));
                }
            }
        }

        try
        {
            // First migration: permanently save ciphertext.
            var firstResult =
                await migrationService.MigrateAsync(
                    connectionString,
                    dryRun: false);

            Assert.False(firstResult.DryRun);

            Assert.Equal(
                11317,
                firstResult.ProcessedRows);

            Assert.Equal(
                originalValues.Count,
                firstResult.EncryptedFields);

            Assert.Equal(
                0,
                firstResult.SkippedFields);

            // Verify every non-null migrated field.
            foreach (var original in originalValues)
            {
                string sql =
                    $"SELECT \"{original.Column}\" " +
                    $"FROM public.\"{original.Table}\" " +
                    "WHERE id = @id";

                await using var command =
                    new NpgsqlCommand(sql, connection);

                command.Parameters.AddWithValue(
                    "id",
                    original.Id);

                string storedValue =
                    (string)(
                        await command.ExecuteScalarAsync())!;

                // Verify that plaintext is no longer stored.
                Assert.True(
                    !string.Equals(
                        original.Value,
                        storedValue,
                        StringComparison.Ordinal),
                    "A migrated field still contains plaintext.");

                // Verify the ciphertext format without exposing values.
                Assert.True(
                    storedValue.StartsWith(
                        "v1:migration-test:",
                        StringComparison.Ordinal),
                    "Unexpected ciphertext format.");

                // Verify that the original value can be recovered.
                Assert.True(
                    string.Equals(
                        original.Value,
                        encryptionService.Decrypt(
                            storedValue,
                            $"{original.Table}.{original.Column}"),
                        StringComparison.Ordinal),
                    "Migrated field verification failed.");
            }

            var afterFirst =
                await GetSnapshotAsync(connectionString);

            // All table row counts must remain unchanged.
            foreach (string table in Tables)
            {
                Assert.Equal(
                    before[table].RowCount,
                    afterFirst[table].RowCount);

                // Tables outside the migration remain unchanged.
                if (!fields.ContainsKey(table))
                {
                    Assert.Equal(
                        before[table].Fingerprint,
                        afterFirst[table].Fingerprint);
                }
            }

            // Second migration: existing ciphertext must be skipped.
            var secondResult =
                await migrationService.MigrateAsync(
                    connectionString,
                    dryRun: false);

            Assert.Equal(
                0,
                secondResult.EncryptedFields);

            Assert.Equal(
                0,
                secondResult.ChangedRows);

            Assert.Equal(
                originalValues.Count,
                secondResult.SkippedFields);

            var afterSecond =
                await GetSnapshotAsync(connectionString);

            // The second migration must not change any table.
            foreach (string table in Tables)
            {
                Assert.Equal(
                    afterFirst[table],
                    afterSecond[table]);
            }
        }
        finally
        {
            // Restore the original plaintext test dataset.
            await using var transaction =
                await connection.BeginTransactionAsync();

            foreach (var original in originalValues)
            {
                string sql =
                    $"UPDATE public.\"{original.Table}\" " +
                    $"SET \"{original.Column}\" = @value " +
                    "WHERE id = @id";

                await using var command =
                    new NpgsqlCommand(
                        sql,
                        connection,
                        transaction);

                command.Parameters.AddWithValue(
                    "value",
                    original.Value);

                command.Parameters.AddWithValue(
                    "id",
                    original.Id);

                await command.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        }

        // Verify that the original dataset was restored.
        var restored =
            await GetSnapshotAsync(connectionString);

        foreach (string table in Tables)
        {
            Assert.Equal(
                before[table],
                restored[table]);
        }
    }

    private sealed record TableSnapshot(
        long RowCount,
        string Fingerprint);
}
