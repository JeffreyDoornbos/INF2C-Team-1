using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>FR-4: test sleuteluitgifte, vervanging, scope, logging, concurrentie en databasebewaking met echte PostgreSQL.</summary>
[Collection("PostgreSQL API")]
public sealed class ApiKeyManagementTests(PostgresFixture fixture)
{
    private static object Body(string app = "FR-4 scanner") => new { app, endpoint_access = new Dictionary<string, object> { ["items"] = new Dictionary<string, bool> { ["GET"] = true } } };

    public static IEnumerable<object[]> ManagementCases()
    {
        foreach (var actor in new[] { "root", "admin", "user" })
        foreach (var target in new[] { "root", "admin", "user" })
        foreach (var action in new[] { "create", "replace", "revoke" })
            yield return [actor, target, action, actor == "root" && target == "admin" || actor == "admin" && target == "user"];
    }

    /// <summary>Alle 27 actor/doel/actie-combinaties bewijzen dat sleutelbeheer de accountgrenzen niet omzeilt.</summary>
    [Theory, MemberData(nameof(ManagementCases))]
    public async Task Management_RespectsHierarchy(string actorRole, string targetRole, string action, bool allowed)
    {
        var actor = await Seed(actorRole);
        var target = await Seed(targetRole);
        using var client = Client(actor.Secret);
        using var response = action switch
        {
            "create" => await client.PostAsJsonAsync($"/api/v1/api_keys/{target.AccountId}", Body()),
            "replace" => await client.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body()),
            _ => await client.DeleteAsync($"/api/v1/api_keys/{target.KeyId}")
        };
        Assert.Equal(!allowed ? 403 : action == "revoke" ? 204 : action == "create" && targetRole == "user" ? 409 : 201, (int)response.StatusCode);
        await using var db = fixture.CreateContext();
        var original = await db.ApiKeys.FindAsync(target.KeyId);
        Assert.Equal(!allowed || action == "create", original!.IsActive);
        if (targetRole == "user") Assert.True(await db.ApiKeys.CountAsync(x => x.AccountId == target.AccountId && x.IsActive) <= 1);
    }

    /// <summary>Uitgifte toont de sleutel eenmalig, bewaart alleen de hash, weigert een tweede key en ondersteunt vervanging/intrekking.</summary>
    [Fact]
    public async Task UserKey_LifecycleAndScope_DoNotLeakSecrets()
    {
        var manager = await Seed("admin");
        var user = await Seed("user", withKey: false);
        using var client = Client(manager.Secret);
        using var first = await client.PostAsJsonAsync($"/api/v1/api_keys/{user.AccountId}", Body());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        var issued = await ReadKey(first);
        await AssertAccess(issued.Secret, HttpStatusCode.OK, HttpStatusCode.Forbidden);
        using var duplicate = await client.PostAsJsonAsync($"/api/v1/api_keys/{user.AccountId}", Body());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var replacement = await client.PutAsJsonAsync($"/api/v1/api_keys/{user.AccountId}/replace", Body("Replacement"));
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        Assert.True(replacement.Headers.CacheControl?.NoStore);
        var next = await ReadKey(replacement);
        Assert.NotEqual(issued.Secret, next.Secret);
        await AssertAccess(issued.Secret, HttpStatusCode.Unauthorized);
        await AssertAccess(next.Secret, HttpStatusCode.OK, HttpStatusCode.Forbidden);
        using var metadata = await client.GetAsync($"/api/v1/api_keys/{user.AccountId}");
        var raw = await metadata.Content.ReadAsStringAsync();
        await using (var db = fixture.CreateContext())
        {
            var keys = await db.ApiKeys.Where(x => x.AccountId == user.AccountId).ToListAsync();
            Assert.Equal(2, keys.Count);
            Assert.Single(keys, x => x.IsActive);
            Assert.Equal(ApiKeySecrets.Hash(next.Secret), keys.Single(x => x.Id == next.Id).KeyHash);
            Assert.All(keys, x => Assert.DoesNotContain(x.KeyHash, raw));
        }
        Assert.DoesNotContain(issued.Secret, raw);
        Assert.DoesNotContain(next.Secret, raw);
        Assert.DoesNotContain("api_key", raw);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var revoke = await client.DeleteAsync($"/api/v1/api_keys/{next.Id}");
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }
        await AssertAccess(next.Secret, HttpStatusCode.Unauthorized);
        using var reissue = await client.PostAsJsonAsync($"/api/v1/api_keys/{user.AccountId}", Body());
        Assert.Equal(HttpStatusCode.Created, reissue.StatusCode);
    }

    /// <summary>Gelijktijdige uitgifte geeft één 201 en één 409, met één actieve sleutel in de database.</summary>
    [Fact]
    public async Task ConcurrentCreation_AllowsOnlyOneUserKey()
    {
        var manager = await Seed("admin");
        var target = await Seed("user", false);
        using var a = Client(manager.Secret); using var b = Client(manager.Secret);
        var results = await Task.WhenAll(a.PostAsJsonAsync($"/api/v1/api_keys/{target.AccountId}", Body()), b.PostAsJsonAsync($"/api/v1/api_keys/{target.AccountId}", Body()));
        try { Assert.Equal(new[] { 201, 409 }, results.Select(x => (int)x.StatusCode).OrderBy(x => x)); }
        finally { foreach (var response in results) response.Dispose(); }
        await using var db = fixture.CreateContext();
        Assert.Equal(1, await db.ApiKeys.CountAsync(x => x.AccountId == target.AccountId && x.IsActive));
    }

    /// <summary>Gelijktijdige vervangingen laten slechts de laatst gecommitte sleutelwaarde bruikbaar.</summary>
    [Fact]
    public async Task ConcurrentReplacement_LeavesOneActiveKey()
    {
        var manager = await Seed("admin"); var target = await Seed("user");
        using var a = Client(manager.Secret); using var b = Client(manager.Secret);
        var responses = await Task.WhenAll(a.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body()), b.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body()));
        var keys = new List<(int Id, string Secret)>();
        foreach (var response in responses)
        {
            using (response) { Assert.Equal(HttpStatusCode.Created, response.StatusCode); keys.Add(await ReadKey(response)); }
        }
        await using var db = fixture.CreateContext();
        var active = await db.ApiKeys.SingleAsync(x => x.AccountId == target.AccountId && x.IsActive);
        foreach (var key in keys) await AssertAccess(key.Secret, key.Id == active.Id ? HttpStatusCode.OK : HttpStatusCode.Unauthorized);
        await AssertAccess(target.Secret, HttpStatusCode.Unauthorized);
    }

    /// <summary>Vervanging en soft delete worden geserialiseerd; geen enkele sleutel blijft bruikbaar.</summary>
    [Fact]
    public async Task ConcurrentReplaceAndSoftDelete_RevokeEverything()
    {
        var manager = await Seed("admin"); var target = await Seed("user");
        using var a = Client(manager.Secret); using var b = Client(manager.Secret);
        var replaceTask = a.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body());
        var deleteTask = b.DeleteAsync($"/api/v1/accounts/{target.AccountId}");
        using var replaced = await replaceTask; using var deleted = await deleteTask;
        Assert.Contains((int)replaced.StatusCode, new[] { 201, 409 });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        if (replaced.IsSuccessStatusCode) await AssertAccess((await ReadKey(replaced)).Secret, HttpStatusCode.Unauthorized);
        await AssertAccess(target.Secret, HttpStatusCode.Unauthorized);
        await using var db = fixture.CreateContext();
        Assert.False(await db.ApiKeys.AnyAsync(x => x.AccountId == target.AccountId && x.IsActive));
    }

    /// <summary>Foutieve vervanging wijzigt bestaande toegang niet; ook ontbrekende en inactieve accounts zijn afgevangen.</summary>
    [Fact]
    public async Task InvalidReplacement_IsAtomicAndReturnsDocumentedErrors()
    {
        var manager = await Seed("admin"); var target = await Seed("user");
        using var client = Client(manager.Secret);
        foreach (var body in new object[] { new { app = " ", endpoint_access = new { items = new { GET = true } } }, new { app = "Test", endpoint_access = new { unknown = new { GET = true } } }, new { app = "Test", endpoint_access = new { items = new { get = true } } } })
        {
            using var response = await client.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        await AssertAccess(target.Secret, HttpStatusCode.OK);
        using var missing = await client.PutAsJsonAsync("/api/v1/api_keys/2147483647/replace", Body());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var deleted = await client.DeleteAsync($"/api/v1/accounts/{target.AccountId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var inactive = await client.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body());
        Assert.Equal(HttpStatusCode.Conflict, inactive.StatusCode);
    }

    /// <summary>De database weigert een tweede actieve user-key ook buiten de controller.</summary>
    [Fact]
    public async Task Database_RejectsSecondActiveUserKey()
    {
        var target = await Seed("user");
        await using var db = fixture.CreateContext();
        db.ApiKeys.Add(Key(target.AccountId));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("single_active_user_api_key", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
    }

    /// <summary>De migratie bewaart de nieuwste user-key en alle historie; meerdere admin-keys blijven toegestaan.</summary>
    [Fact]
    public async Task Migration_NormalizesLegacyUserKeysWithoutRestoringRevokedAccess()
    {
        await using var isolated = new FixtureScope();
        await isolated.Fixture.InitializeAsync();
        await using var db = isolated.Fixture.CreateContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261206173404_AddAccountPiiEncryption");
        var user = new Account { Name = "Legacy", Email = "legacy-fr4@example.invalid", Role = "user", ApiKeys = [Key(0), Key(0)] };
        db.Accounts.Add(user); await db.SaveChangesAsync();
        var newest = user.ApiKeys.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First().Id;
        await migrator.MigrateAsync(); db.ChangeTracker.Clear();
        Assert.Equal(newest, (await db.ApiKeys.SingleAsync(x => x.AccountId == user.Id && x.IsActive)).Id);
        Assert.Equal(2, await db.ApiKeys.CountAsync(x => x.AccountId == user.Id));
        await migrator.MigrateAsync("20261206173404_AddAccountPiiEncryption");
        Assert.Equal(1, await db.ApiKeys.CountAsync(x => x.AccountId == user.Id && x.IsActive));
    }

    /// <summary>Headers, verkeerd gebruikte query-sleutels en uitgifte/vervangingsresponses lekken geen secrets of hashes naar logs.</summary>
    [Fact]
    public async Task Logs_DoNotContainKeyValuesOrHashes()
    {
        var manager = await Seed("admin"); var target = await Seed("user");
        using var logs = new CaptureLogs();
        await using var factory = new ApiFactory(fixture.ConnectionString).WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient(); client.DefaultRequestHeaders.Remove("API_KEY"); client.DefaultRequestHeaders.Add("API_KEY", manager.Secret);
        using var replacement = await client.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body());
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        var issued = await ReadKey(replacement);
        client.DefaultRequestHeaders.Remove("API_KEY"); client.DefaultRequestHeaders.Add("API_KEY", issued.Secret);
        using var denied = await client.GetAsync("/api/v1/accounts?api_key=" + issued.Secret);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var text = string.Join('\n', logs.Messages);
        Assert.NotEmpty(logs.Messages);
        foreach (var secret in new[] { manager.Secret, target.Secret, issued.Secret })
        { Assert.DoesNotContain(secret, text); Assert.DoesNotContain(ApiKeySecrets.Hash(secret), text); }
    }

    /// <summary>Root vervangt niet de sleutel waarmee hij zelf is aangemeld; extra uitgifte gevolgd door intrekking blijft mogelijk.</summary>
    [Fact]
    public async Task RootOwnReplacement_PreventsLockout()
    {
        var root = await Seed("root");
        using var client = Client(root.Secret);
        using var replace = await client.PutAsJsonAsync($"/api/v1/api_keys/{root.AccountId}/replace", Body());
        Assert.Equal(HttpStatusCode.Conflict, replace.StatusCode);
        await AssertAccess(root.Secret, HttpStatusCode.OK);
        using var extra = await client.PostAsJsonAsync($"/api/v1/api_keys/{root.AccountId}", Body());
        Assert.Equal(HttpStatusCode.Created, extra.StatusCode);
        var second = await ReadKey(extra);
        using var revoke = await client.DeleteAsync($"/api/v1/api_keys/{second.Id}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
    }

    /// <summary>Een databasefout na intrekking maar voor nieuwe uitgifte draait de hele vervanging terug.</summary>
    [Fact]
    public async Task ReplacementInsertFailure_RestoresOriginalKeyByRollback()
    {
        var manager = await Seed("admin"); var user = await Seed("user");
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION public.fr4_test_fail_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.app = 'FR4 rollback failure' THEN RAISE EXCEPTION 'Test-only insertion failure'; END IF;
                RETURN NEW;
            END; $$;
            CREATE TRIGGER fr4_test_fail_insert BEFORE INSERT ON public.api_key
            FOR EACH ROW EXECUTE FUNCTION public.fr4_test_fail_insert();
            """);
        try
        {
            using var client = Client(manager.Secret);
            using var failed = await client.PutAsJsonAsync($"/api/v1/api_keys/{user.AccountId}/replace", Body("FR4 rollback failure"));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(1, await db.ApiKeys.CountAsync(x => x.AccountId == user.AccountId && x.IsActive));
            await AssertAccess(user.Secret, HttpStatusCode.OK);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fr4_test_fail_insert ON public.api_key; DROP FUNCTION public.fr4_test_fail_insert();");
        }
    }

    /// <summary>De nieuwe vervangingsroute vereist authenticatie én expliciete PUT-rechten op api_keys.</summary>
    [Fact]
    public async Task Replace_RequiresAuthenticationAndKeyScope()
    {
        var target = await Seed("user");
        using var anonymous = Client("invalid-fr4-key");
        using var unauthenticated = await anonymous.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        var manager = await Seed("admin");
        await using var db = fixture.CreateContext();
        var key = (await db.ApiKeys.FindAsync(manager.KeyId))!;
        key.EndpointAccess = JsonDocument.Parse("""{"api_keys":{"POST":true}}""");
        await db.SaveChangesAsync();
        using var restricted = Client(manager.Secret);
        using var denied = await restricted.PutAsJsonAsync($"/api/v1/api_keys/{target.AccountId}/replace", Body());
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await AssertAccess(target.Secret, HttpStatusCode.OK);
    }

    private async Task AssertAccess(string secret, HttpStatusCode items, HttpStatusCode? warehouses = null)
    {
        using var client = Client(secret); using var response = await client.GetAsync("/api/v1/items");
        Assert.Equal(items, response.StatusCode);
        if (warehouses is { } expected) { using var other = await client.GetAsync("/api/v1/warehouses"); Assert.Equal(expected, other.StatusCode); }
    }
    private HttpClient Client(string secret) { var client = fixture.Factory.CreateClient(); client.DefaultRequestHeaders.Remove("API_KEY"); client.DefaultRequestHeaders.Add("API_KEY", secret); return client; }
    private static async Task<(int Id, string Secret)> ReadKey(HttpResponseMessage response) { using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return (json.RootElement.GetProperty("id").GetInt32(), json.RootElement.GetProperty("api_key").GetString()!); }
    private static ApiKey Key(int id) => new() { AccountId = id, App = "FR-4", KeyHash = ApiKeySecrets.Hash(ApiKeySecrets.Generate()), EndpointAccess = JsonDocument.Parse("""{"*":{"*":true}}""") };
    private async Task<(int AccountId, int KeyId, string Secret)> Seed(string role, bool withKey = true)
    {
        var secret = ApiKeySecrets.Generate(); var key = Key(0); key.KeyHash = ApiKeySecrets.Hash(secret);
        var account = new Account { Name = "FR-4 account", Email = $"fr4-{Guid.NewGuid():N}@example.invalid", Role = role, ApiKeys = withKey ? [key] : [] };
        await using var db = fixture.CreateContext(); db.Accounts.Add(account); await db.SaveChangesAsync(); return (account.Id, key.Id, secret);
    }
    private sealed class FixtureScope : IAsyncDisposable { public PostgresFixture Fixture { get; } = new(); public async ValueTask DisposeAsync() => await Fixture.DisposeAsync(); }
    private sealed class CaptureLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(Messages);
        public void Dispose() { }
        private sealed class CaptureLogger(ConcurrentQueue<string> messages) : ILogger
        { public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null; public bool IsEnabled(LogLevel level) => true; public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception)); }
    }
}
