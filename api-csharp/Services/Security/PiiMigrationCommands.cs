using CargoHub.Api.Configuration;

namespace CargoHub.Api.Services.Security;

public static class PiiMigrationCommands
{
    private static readonly string[] SupportedCommands =
    [
        "--migrate-pii-dry-run",
        "--migrate-pii",
        "--protect-pii"
    ];

    public static bool IsCommand(string argument)
    {
        return SupportedCommands.Contains(
            argument, StringComparer.Ordinal);
    }

    public static async Task ExecuteAsync(
        string command,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        if (!IsCommand(command))
        {
            throw new InvalidOperationException(
                "Unsupported PII migration command.");
        }

        string connectionString =
            configuration.GetConnectionString("CargoHub")
            ?? throw new InvalidOperationException(
                "Database connection is missing.");

        var options = configuration
            .GetSection(PiiEncryptionOptions.SectionName)
            .Get<PiiEncryptionOptions>()
            ?? throw new InvalidOperationException(
                "Encryption configuration is missing.");

        var approvedTarget = PiiMigrationTarget.FromConfiguration(configuration);

        var encryptionService =
            new PiiEncryptionService(options);

        var hashService =
            new EmailLookupHashService(options.EmailLookupKey);

        if (command == "--protect-pii")
        {
            var protectionService =
                new PiiDatabaseProtectionService(
                    encryptionService, hashService, approvedTarget);

            await protectionService.EnableProtectionAsync(
                connectionString, cancellationToken);

            Console.WriteLine(
                "PII database protection enabled successfully.");

            return;
        }

        bool dryRun = command == "--migrate-pii-dry-run";

        var migrationService = new PiiMigrationService(
            encryptionService, hashService, approvedTarget);

        var result = await migrationService.MigrateAsync(
            connectionString, dryRun, cancellationToken);

        // Only report migration statistics, never personal data.
        Console.WriteLine(
            dryRun
                ? "PII migration dry run completed."
                : "PII migration committed successfully.");

        Console.WriteLine($"Dry run: {result.DryRun}");
        Console.WriteLine($"Processed rows: {result.ProcessedRows}");
        Console.WriteLine($"Changed rows: {result.ChangedRows}");
        Console.WriteLine($"Encrypted fields: {result.EncryptedFields}");
        Console.WriteLine($"Skipped fields: {result.SkippedFields}");
        Console.WriteLine($"Null fields: {result.NullFields}");
    }
}
