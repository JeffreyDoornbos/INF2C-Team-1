using Npgsql;
using NpgsqlTypes;

namespace CargoHub.Api.Services.Security;

public sealed class PiiMigrationService
{
    private readonly PiiMigrationTarget? _approvedTarget;
    private readonly IPiiEncryptionService _encryptionService;
    private readonly EmailLookupHashService? _emailLookupHashService;

    public PiiMigrationService(
        IPiiEncryptionService encryptionService,
        EmailLookupHashService? emailLookupHashService = null,
        PiiMigrationTarget? approvedTarget = null)
    {
        _approvedTarget = approvedTarget;
        _encryptionService = encryptionService;
        _emailLookupHashService = emailLookupHashService;
    }

    // Only the approved tables and PII columns may be migrated.
    private static readonly Dictionary<string, string[]> PiiColumns = new()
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

    public async Task<MigrationResult> MigrateAsync(
        string connectionString,
        bool dryRun = true,
        CancellationToken cancellationToken = default)
    {
        var settings = new NpgsqlConnectionStringBuilder(
            connectionString);

        // Keep the existing test allowlist; other targets need explicit approval.
        if (!PiiMigrationTarget.IsAllowed(settings, _approvedTarget))
        {
            throw new InvalidOperationException(
                "Migration is restricted to the GDPR test database.");
        }

        settings.IncludeErrorDetail = false;
        settings.LogParameters = false;

        await using var connection =
            new NpgsqlConnection(settings.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        var columnsToProtect = new Dictionary<string, string[]>(PiiColumns);
        await using (var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='blockage_email_settings' AND column_name='floor_manager_email')", connection))
        {
            if ((bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
                columnsToProtect["blockage_email_settings"] = ["floor_manager_email"];
        }

        await using var transaction =
            await connection.BeginTransactionAsync(
                cancellationToken);

        int processedRows = 0;
        int changedRows = 0;
        int encryptedFields = 0;
        int skippedFields = 0;
        int nullFields = 0;

        try
        {
            // Prevent other writers from modifying the selected tables.
            const string lockSql = """
                LOCK TABLE
                    public.account,
                    public.client,
                    public.supplier,
                    public.warehouse,
                    public."order",
                    public.shipment
                IN SHARE ROW EXCLUSIVE MODE
                """;

            await using (var lockCommand = new NpgsqlCommand(
                lockSql, connection, transaction))
            {
                await lockCommand.ExecuteNonQueryAsync(
                    cancellationToken);
            }

            if (columnsToProtect.ContainsKey("blockage_email_settings"))
            {
                await using var optionalLock = new NpgsqlCommand("LOCK TABLE public.blockage_email_settings IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
                await optionalLock.ExecuteNonQueryAsync(cancellationToken);
            }

            // Migrate account personal data and email lookup hashes.
            var accounts = new List<AccountPiiRecord>();

            const string accountSql = """
                SELECT id, name, email, email_lookup_hash
                FROM public.account
                ORDER BY id
                """;

            await using (var accountCommand = new NpgsqlCommand(
                accountSql, connection, transaction))
            {
                await using var reader =
                    await accountCommand.ExecuteReaderAsync(
                        cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    accounts.Add(new AccountPiiRecord(
                        reader.GetInt32(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.IsDBNull(3)
                            ? null
                            : reader.GetString(3)));
                }
            }

            if (accounts.Count > 0 && _emailLookupHashService is null)
            {
                throw new InvalidOperationException(
                    "Email lookup hash service is required for account migration.");
            }

            foreach (var account in accounts)
            {
                processedRows++;

                // Verify existing encrypted accounts before skipping them.
                if (account.EmailLookupHash is not null)
                {
                    string? originalName = _encryptionService.Decrypt(
                        account.Name, "account.name");

                    string? originalEmail = _encryptionService.Decrypt(
                        account.Email, "account.email");

                    if (originalName is null || originalEmail is null)
                    {
                        throw new InvalidOperationException(
                            "Account decryption verification failed.");
                    }

                    string expectedHash =
                        _emailLookupHashService!.ComputeHash(originalEmail);

                    if (!string.Equals(
                        expectedHash,
                        account.EmailLookupHash,
                        StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "Account email hash verification failed.");
                    }

                    skippedFields += 2;
                    continue;
                }

                // Preserve the existing account email normalization.
                string normalizedEmail =
                    EmailLookupHashService.Normalize(account.Email);

                if (!string.Equals(
                    account.Email,
                    normalizedEmail,
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Existing account email is not normalized.");
                }

                string encryptedName =
                    _encryptionService.Encrypt(account.Name, "account.name")
                    ?? throw new InvalidOperationException(
                        "Account name encryption failed.");

                string encryptedEmail =
                    _encryptionService.Encrypt(account.Email, "account.email")
                    ?? throw new InvalidOperationException(
                        "Account email encryption failed.");

                string emailHash =
                    _emailLookupHashService!.ComputeHash(normalizedEmail);

                // Verify both encrypted account fields.
                if (!string.Equals(
                        account.Name,
                        _encryptionService.Decrypt(encryptedName, "account.name"),
                        StringComparison.Ordinal) ||
                    !string.Equals(
                        account.Email,
                        _encryptionService.Decrypt(encryptedEmail, "account.email"),
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Account encryption verification failed.");
                }

                const string updateAccountSql = """
                    UPDATE public.account
                    SET name = @name,
                        email = @email,
                        email_lookup_hash = @emailHash
                    WHERE id = @id
                    """;

                await using var updateAccountCommand =
                    new NpgsqlCommand(
                        updateAccountSql,
                        connection,
                        transaction);

                updateAccountCommand.Parameters.AddWithValue(
                    "name", NpgsqlDbType.Text, encryptedName);

                updateAccountCommand.Parameters.AddWithValue(
                    "email", NpgsqlDbType.Text, encryptedEmail);

                updateAccountCommand.Parameters.AddWithValue(
                    "emailHash", NpgsqlDbType.Varchar, emailHash);

                updateAccountCommand.Parameters.AddWithValue(
                    "id", NpgsqlDbType.Integer, account.Id);

                int affectedAccounts =
                    await updateAccountCommand.ExecuteNonQueryAsync(
                        cancellationToken);

                if (affectedAccounts != 1)
                {
                    throw new InvalidOperationException(
                        "Unexpected number of updated accounts.");
                }

                changedRows++;
                encryptedFields += 2;
            }

            foreach (var table in columnsToProtect)
            {
                string tableName = table.Key;
                string[] columns = table.Value;

                var records = new List<PiiRecord>();

                string selectedColumns = string.Join(
                    ", ", columns.Select(QuoteIdentifier));

                string selectSql =
                    $"SELECT id, {selectedColumns} " +
                    $"FROM public.{QuoteIdentifier(tableName)} " +
                    "ORDER BY id";

                // Read raw database values without EF Core converters.
                await using (var selectCommand = new NpgsqlCommand(
                    selectSql, connection, transaction))
                {
                    await using var reader =
                        await selectCommand.ExecuteReaderAsync(
                            cancellationToken);

                    while (await reader.ReadAsync(cancellationToken))
                    {
                        var values =
                            new Dictionary<string, string?>();

                        for (int i = 0; i < columns.Length; i++)
                        {
                            values[columns[i]] =
                                reader.IsDBNull(i + 1)
                                    ? null
                                    : reader.GetString(i + 1);
                        }

                        records.Add(new PiiRecord(
                            reader.GetInt32(0),
                            values));
                    }
                }

                foreach (var record in records)
                {
                    processedRows++;

                    var changedValues =
                        new Dictionary<string, string>();

                    foreach (var entry in record.Values)
                    {
                        string columnName = entry.Key;
                        string? originalValue = entry.Value;

                        string field =
                            $"{tableName}.{columnName}";

                        if (originalValue is null)
                        {
                            nullFields++;
                            continue;
                        }

                        // Verify existing ciphertext before skipping it.
                        if (originalValue.StartsWith(
                            "v1:", StringComparison.Ordinal))
                        {
                            _encryptionService.Decrypt(
                                originalValue, field);

                            skippedFields++;
                            continue;
                        }

                        string encryptedValue =
                            _encryptionService.Encrypt(
                                originalValue, field)
                            ?? throw new InvalidOperationException(
                                "Encryption returned an invalid result.");

                        // Verify encryption before updating the database.
                        string? decryptedValue =
                            _encryptionService.Decrypt(
                                encryptedValue, field);

                        if (!string.Equals(
                            originalValue,
                            decryptedValue,
                            StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException(
                                "Encryption verification failed.");
                        }

                        changedValues[columnName] = encryptedValue;
                        encryptedFields++;
                    }

                    if (changedValues.Count == 0)
                    {
                        continue;
                    }

                    changedRows++;

                    // Use parameters for all encrypted values.
                    var assignments = changedValues.Keys
                        .Select(column =>
                            $"{QuoteIdentifier(column)} = @{column}");

                    string updateSql =
                        $"UPDATE public.{QuoteIdentifier(tableName)} " +
                        $"SET {string.Join(", ", assignments)} " +
                        "WHERE id = @id";

                    await using var updateCommand =
                        new NpgsqlCommand(
                            updateSql,
                            connection,
                            transaction);

                    foreach (var value in changedValues)
                    {
                        updateCommand.Parameters.AddWithValue(
                            value.Key,
                            NpgsqlDbType.Text,
                            value.Value);
                    }

                    updateCommand.Parameters.AddWithValue(
                        "id",
                        NpgsqlDbType.Integer,
                        record.Id);

                    int affectedRows =
                        await updateCommand.ExecuteNonQueryAsync(
                            cancellationToken);

                    if (affectedRows != 1)
                    {
                        throw new InvalidOperationException(
                            "Unexpected number of updated records.");
                    }
                }
            }

            if (dryRun)
            {
                // Test the complete migration without saving changes.
                await transaction.RollbackAsync(
                    cancellationToken);
            }
            else
            {
                await transaction.CommitAsync(
                    cancellationToken);
            }

            return new MigrationResult(
                processedRows,
                changedRows,
                encryptedFields,
                skippedFields,
                nullFields,
                dryRun);
        }
        catch
        {
            // Roll back the migration if any operation fails.
            await transaction.RollbackAsync(
                CancellationToken.None);

            throw;
        }
    }

    private static string QuoteIdentifier(string identifier)
    {
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    private sealed record PiiRecord(
        int Id,
        Dictionary<string, string?> Values);

    private sealed record AccountPiiRecord(
        int Id,
        string Name,
        string Email,
        string? EmailLookupHash);

    public sealed record MigrationResult(
        int ProcessedRows,
        int ChangedRows,
        int EncryptedFields,
        int SkippedFields,
        int NullFields,
        bool DryRun);
}
