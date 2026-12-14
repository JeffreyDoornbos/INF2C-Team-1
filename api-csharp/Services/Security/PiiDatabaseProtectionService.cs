using Npgsql;

namespace CargoHub.Api.Services.Security;

public sealed class PiiDatabaseProtectionService
{
    private static readonly Dictionary<string, string[]> ProtectedColumns = new()
    {
        ["client"] =
        [
            "name", "address", "city", "zip_code",
            "province", "country", "contact_name",
            "contact_phone", "contact_email"
        ],

        ["supplier"] =
        [
            "name", "address", "city", "zip_code",
            "province", "country", "contact_name",
            "phone_number"
        ],

        ["warehouse"] =
        [
            "name", "address", "city", "zip_code",
            "province", "country", "contact_name",
            "contact_phone", "contact_email"
        ],

        ["order"] = ["shipping_notes"],

        ["shipment"] = ["carrier_name"],

        ["account"] = ["name", "email"]
    };

    private readonly PiiMigrationTarget? _approvedTarget;
    private readonly IPiiEncryptionService _encryptionService;
    private readonly EmailLookupHashService _emailLookupHashService;

    public PiiDatabaseProtectionService(
        IPiiEncryptionService encryptionService,
        EmailLookupHashService emailLookupHashService,
        PiiMigrationTarget? approvedTarget = null)
    {
        _approvedTarget = approvedTarget;
        _encryptionService = encryptionService;
        _emailLookupHashService = emailLookupHashService;
    }

    public async Task EnableProtectionAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        var settings = new NpgsqlConnectionStringBuilder(
            connectionString);

        // Keep the existing test allowlist; other targets need explicit approval.
        if (!PiiMigrationTarget.IsAllowed(settings, _approvedTarget))
        {
            throw new InvalidOperationException(
                "Database protection is restricted to GDPR test databases.");
        }

        settings.IncludeErrorDetail = false;
        settings.LogParameters = false;

        await using var connection =
            new NpgsqlConnection(settings.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        var columnsToProtect = new Dictionary<string, string[]>(ProtectedColumns);
        await using (var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='blockage_email_settings' AND column_name='floor_manager_email')", connection))
        {
            if ((bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
                columnsToProtect["blockage_email_settings"] = ["floor_manager_email"];
        }

        await using var transaction =
            await connection.BeginTransactionAsync(
                cancellationToken);

        // Prevent concurrent writes while verifying and protecting data.
        const string lockSql = """
            LOCK TABLE
                public.account,
                public.client,
                public.supplier,
                public.warehouse,
                public."order",
                public.shipment
            IN ACCESS EXCLUSIVE MODE
            """;

        await using (var command = new NpgsqlCommand(
            lockSql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (columnsToProtect.ContainsKey("blockage_email_settings"))
        {
            await using var optionalLock = new NpgsqlCommand("LOCK TABLE public.blockage_email_settings IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
            await optionalLock.ExecuteNonQueryAsync(cancellationToken);
        }

        // Verify all existing ciphertext before enabling constraints.
        foreach (var table in columnsToProtect)
        {
            foreach (string column in table.Value)
            {
                string field = $"{table.Key}.{column}";

                string sql =
                    $"SELECT {QuoteIdentifier(column)} " +
                    $"FROM public.{QuoteIdentifier(table.Key)} " +
                    $"WHERE {QuoteIdentifier(column)} IS NOT NULL";

                await using var command = new NpgsqlCommand(
                    sql, connection, transaction);

                await using var reader =
                    await command.ExecuteReaderAsync(
                        cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    string value = reader.GetString(0);

                    if (!value.StartsWith(
                        "v1:", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            $"Unencrypted data detected in {field}.");
                    }

                    // Authenticate the ciphertext using its field identifier.
                    _encryptionService.Decrypt(value, field);
                }
            }
        }

        // Verify account email hashes against decrypted email addresses.
        const string accountSql = """
            SELECT email, email_lookup_hash
            FROM public.account
            """;

        await using (var command = new NpgsqlCommand(
            accountSql, connection, transaction))
        {
            await using var reader =
                await command.ExecuteReaderAsync(
                    cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.IsDBNull(1))
                {
                    throw new InvalidOperationException(
                        "An account is missing its email lookup hash.");
                }

                string email = _encryptionService.Decrypt(
                    reader.GetString(0), "account.email")
                    ?? throw new InvalidOperationException(
                        "Account email verification failed.");

                string expectedHash =
                    _emailLookupHashService.ComputeHash(email);

                if (!string.Equals(
                    expectedHash,
                    reader.GetString(1),
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Account email hash verification failed.");
                }
            }
        }

        // Reject new plaintext values in all protected columns.
        foreach (var table in columnsToProtect)
        {
            foreach (string column in table.Value)
            {
                string constraintName =
                    $"ck_pii_{table.Key}_{column}";

                string tableName =
                    QuoteIdentifier(table.Key);

                string columnName =
                    QuoteIdentifier(column);

                string constraint =
                    QuoteIdentifier(constraintName);

                string sql = $$"""
                    ALTER TABLE public.{{tableName}}
                    DROP CONSTRAINT IF EXISTS {{constraint}};

                    ALTER TABLE public.{{tableName}}
                    ADD CONSTRAINT {{constraint}}
                    CHECK (
                        {{columnName}} IS NULL
                        OR {{columnName}} ~ '^v1:[A-Za-z0-9_-]{1,64}:[A-Za-z0-9+/]+={0,2}$'
                    );
                    """;

                await using var command = new NpgsqlCommand(
                    sql, connection, transaction);

                await command.ExecuteNonQueryAsync(
                    cancellationToken);
            }
        }

        // Require an email lookup hash for every account.
        const string accountProtectionSql = """
            ALTER TABLE public.account
            DROP CONSTRAINT IF EXISTS ck_pii_account_email_hash;

            ALTER TABLE public.account
            ADD CONSTRAINT ck_pii_account_email_hash
            CHECK (
                email_lookup_hash IS NOT NULL
                AND email_lookup_hash ~ '^[0-9a-f]{64}$'
            );
            """;

        await using (var command = new NpgsqlCommand(
            accountProtectionSql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static string QuoteIdentifier(string identifier)
    {
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
}
