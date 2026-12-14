
using Npgsql;

namespace CargoHub.Api.Services.Security;

public static class PiiStartupValidator
{
    public static async Task ValidateAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        bool required = configuration.GetValue<bool>(
            "Encryption:Required");

        bool enabled = configuration.GetValue<bool>(
            "Encryption:Enabled");

        if (required && !enabled)
        {
            throw new InvalidOperationException(
                "PII encryption is required but disabled.");
        }

        if (!enabled)
        {
            return;
        }

        string connectionString =
            configuration.GetConnectionString("CargoHub")
            ?? throw new InvalidOperationException(
                "Database connection is missing.");

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync(cancellationToken);

        var protectedColumns = new Dictionary<string, string[]>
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
            ["account"] = ["name", "email", "email_hash"]
        };

        await using (var exists = new NpgsqlCommand("SELECT to_regclass('public.blockage_email_settings') IS NOT NULL", connection))
        {
            if ((bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
                protectedColumns["blockage_email_settings"] = ["floor_manager_email"];
        }

        const string sql = """
            SELECT t.relname, c.conname
            FROM pg_constraint c
            JOIN pg_class t ON t.oid = c.conrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE n.nspname = 'public'
              AND c.contype = 'c'
              AND c.convalidated
              AND left(c.conname, 7) = 'ck_pii_'
            """;

        var existing = new HashSet<(string Table, string Constraint)>();

        await using (var command = new NpgsqlCommand(sql, connection))
        {
            await using var reader =
                await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                existing.Add((
                    reader.GetString(0),
                    reader.GetString(1)));
            }
        }

        foreach (var table in protectedColumns)
        {
            foreach (string column in table.Value)
            {
                string constraint =
                    $"ck_pii_{table.Key}_{column}";

                if (!existing.Contains((table.Key, constraint)))
                {
                    throw new InvalidOperationException(
                        "PII database protection is incomplete. " +
                        "Complete the migration before starting the API.");
                }
            }
        }

        Console.WriteLine(
            "PII startup validation completed successfully.");
    }
}
