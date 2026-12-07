using Npgsql;

namespace CargoHub.Api.Services.Security;

public sealed record PiiMigrationTarget(
    string Host, int Port, string Database, string Username)
{
    public static PiiMigrationTarget? FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection("Encryption:Migration");
        if (!section.GetValue<bool>("AllowNonTestDatabase"))
        {
            return null;
        }

        string? host = section["ApprovedHost"];
        int port = section.GetValue<int>("ApprovedPort");
        string? database = section["ApprovedDatabase"];
        string? username = section["ApprovedUsername"];

        if (string.IsNullOrWhiteSpace(host) || host.Contains(',') ||
            port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(database) ||
            string.IsNullOrWhiteSpace(username))
        {
            throw new InvalidOperationException(
                "Explicit PII migration target configuration is incomplete.");
        }

        return new PiiMigrationTarget(host, port, database, username);
    }

    public static bool IsAllowed(
        NpgsqlConnectionStringBuilder settings,
        PiiMigrationTarget? approvedTarget)
    {
        bool dedicatedTestDatabase =
            settings.Host == "127.0.0.1" &&
            settings.Port == 55433 &&
            (settings.Database == "cargohub_import_test_gdpr" ||
             settings.Database == "cargohub_gdpr_account_migration_test") &&
            settings.Username == "gdpr_test";

        if (approvedTarget is null)
        {
            return dedicatedTestDatabase;
        }

        return settings.Host == approvedTarget.Host &&
            settings.Port == approvedTarget.Port &&
            settings.Database == approvedTarget.Database &&
            settings.Username == approvedTarget.Username;
    }
}
