using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>Controleert eerste root-initialisatie en relationele beveiligingsregels in een eigen wegwerpdatabase.</summary>
[Collection("PostgreSQL API")]
public sealed class RootBootstrapTests(PostgresFixture fixture)
{
    /// <summary>Gelijktijdige bootstrap maakt exact één root en één gehashte sleutel; herhalen wijzigt niets.</summary>
    [Fact]
    public async Task Bootstrap_IsExplicitConcurrentSafeAndDoesNotResetExistingRoot()
    {
        await using var database = await EmptyDatabase.Create(fixture.ConnectionString);
        var secret = ApiKeySecrets.Generate();
        var config = Config(secret);
        await using var first = database.Context();
        await using var second = database.Context();
        var results = await Task.WhenAll(RootBootstrap.InitializeAsync(first, config), RootBootstrap.InitializeAsync(second, config));
        Assert.Single(results, x => x);
        await using var verify = database.Context();
        var account = Assert.Single(await verify.Accounts.Include(x => x.ApiKeys).ToListAsync());
        Assert.Equal("root", account.Role);
        Assert.Equal("bootstrap@example.invalid", account.Email);
        var key = Assert.Single(account.ApiKeys);
        Assert.Equal(ApiKeySecrets.Hash(secret), key.KeyHash);
        Assert.NotEqual(secret, key.KeyHash);
        Assert.True(AccessRules.KeyAllows(key.EndpointAccess.RootElement, "accounts", "POST"));
        Assert.False(await RootBootstrap.InitializeAsync(verify, Config(ApiKeySecrets.Generate())));
        Assert.Equal(key.KeyHash, (await verify.ApiKeys.AsNoTracking().SingleAsync()).KeyHash);
    }

    /// <summary>Onvolledige configuratie laat geen half aangemaakt root-account achter.</summary>
    [Fact]
    public async Task Bootstrap_MissingSecretRollsBackWithoutAccounts()
    {
        await using var database = await EmptyDatabase.Create(fixture.ConnectionString);
        await using var db = database.Context();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RootBootstrap.InitializeAsync(db, Config("")));
        Assert.Empty(await db.Accounts.ToListAsync());
        Assert.Empty(await db.ApiKeys.ToListAsync());
    }

    /// <summary>PostgreSQL zelf weigert ongeldige rollen, dubbele e-mails, losse sleutels en dubbele sleutelhashes.</summary>
    [Fact]
    public async Task Schema_EnforcesAccountAndKeyConstraints()
    {
        await using var database = await EmptyDatabase.Create(fixture.ConnectionString);
        await using (var db = database.Context()) await RootBootstrap.InitializeAsync(db, Config(ApiKeySecrets.Generate()));
        foreach (var account in new[]
        {
            new Account { Name = "Invalid role", Email = "bad-role@example.invalid", Role = "superuser" },
            new Account { Name = "Duplicate", Email = "bootstrap@example.invalid", Role = "user" },
            new Account { Name = "Not normalized", Email = "UPPER@example.invalid", Role = "user" },
            new Account { Name = " ", Email = "blank@example.invalid", Role = "user" }
        })
        {
            await using var db = database.Context();
            db.Accounts.Add(account);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = database.Context())
        {
            db.ApiKeys.Add(new ApiKey { AccountId = int.MaxValue, App = "Invalid", KeyHash = ApiKeySecrets.Hash(ApiKeySecrets.Generate()) });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = database.Context())
        {
            var key = await db.ApiKeys.SingleAsync();
            db.ApiKeys.Add(new ApiKey { AccountId = key.AccountId, App = "Duplicate", KeyHash = key.KeyHash });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    private static IConfiguration Config(string secret) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Bootstrap:Root:Name"] = "Bootstrap root", ["Bootstrap:Root:Email"] = "BOOTSTRAP@example.invalid",
        ["Bootstrap:Root:ApiKey"] = secret
    }).Build();

    private sealed class EmptyDatabase(string admin, string name, string connection) : IAsyncDisposable
    {
        public CargoHubDbContext Context() => new(new DbContextOptionsBuilder<CargoHubDbContext>().UseNpgsql(connection).Options);
        public static async Task<EmptyDatabase> Create(string admin)
        {
            var name = "cargohub_rbac_" + Guid.NewGuid().ToString("N");
            await Execute(admin, $"CREATE DATABASE \"{name}\"");
            var database = new EmptyDatabase(admin, name, new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString);
            try
            {
                await using var db = database.Context();
                await db.Database.MigrateAsync();
                return database;
            }
            catch { await database.DisposeAsync(); throw; }
        }
        public ValueTask DisposeAsync() => new(Execute(admin, $"DROP DATABASE \"{name}\" WITH (FORCE)"));
        private static async Task Execute(string connection, string sql)
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var command = new NpgsqlCommand(sql, db);
            await command.ExecuteNonQueryAsync();
        }
    }
}
