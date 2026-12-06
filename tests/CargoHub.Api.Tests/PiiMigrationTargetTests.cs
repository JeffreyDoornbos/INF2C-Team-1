using CargoHub.Api.Services.Security;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

public sealed class PiiMigrationTargetTests
{
    [Fact]
    public void DedicatedTestTargetRemainsAllowed()
    {
        var settings = new NpgsqlConnectionStringBuilder(
            "Host=127.0.0.1;Port=55433;Database=cargohub_import_test_gdpr;Username=gdpr_test");
        Assert.True(PiiMigrationTarget.IsAllowed(settings, null));
    }

    [Theory]
    [InlineData("localhost", 5432, "cargohub", "postgres")]
    [InlineData("db", 5432, "cargohub_v2", "cargohub")]
    public void NonTestTargetRequiresExactApproval(
        string host, int port, string database, string username)
    {
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = host, Port = port, Database = database, Username = username
        };
        Assert.False(PiiMigrationTarget.IsAllowed(settings, null));
        var approved = new PiiMigrationTarget(host, port, database, username);
        Assert.True(PiiMigrationTarget.IsAllowed(settings, approved));
        Assert.False(PiiMigrationTarget.IsAllowed(settings, approved with { Database = "other" }));
        Assert.False(PiiMigrationTarget.IsAllowed(settings, approved with { Host = "other" }));
        Assert.False(PiiMigrationTarget.IsAllowed(settings, approved with { Port = 5433 }));
        Assert.False(PiiMigrationTarget.IsAllowed(settings, approved with { Username = "other" }));
    }
}
