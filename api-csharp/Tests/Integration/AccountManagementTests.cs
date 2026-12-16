using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>FR-3: controleert de PO-rollenverdeling, account-CRUD, soft delete en directe intrekking met echte PostgreSQL.</summary>
[Collection("PostgreSQL API")]
public sealed class AccountManagementTests(PostgresFixture fixture)
{
    public static IEnumerable<object[]> TargetCases()
    {
        foreach (var actor in new[] { "root", "admin", "user" })
        foreach (var target in new[] { "root", "admin", "user" })
        foreach (var method in new[] { "GET", "PUT", "DELETE" })
            yield return [actor, target, method, actor == "root" && target == "admin" || actor == "admin" && target == "user"];
    }

    /// <summary>Alle 27 combinaties van actor, doelaccounttype en actie controleren zowel status als blijvende data.</summary>
    [Theory]
    [MemberData(nameof(TargetCases))]
    public async Task AccountTargets_RespectRoleHierarchy(string actorRole, string targetRole, string method, bool allowed)
    {
        var actor = await Seed(actorRole);
        var target = await Seed(targetRole);
        using var client = Client(actor.Key);
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/v1/accounts/{target.Id}");
        if (method == "PUT") request.Content = JsonContent.Create(new { name = "Bijgewerkt", email = target.Email, role = targetRole, is_active = true });
        using var response = await client.SendAsync(request);
        Assert.Equal(allowed ? method == "DELETE" ? 204 : 200 : 403, (int)response.StatusCode);
        await using var db = fixture.CreateContext();
        var stored = await db.Accounts.FindAsync(target.Id);
        Assert.NotNull(stored);
        Assert.Equal(targetRole, stored.Role);
        Assert.Equal(!(allowed && method == "DELETE"), stored.IsActive);
        if (!allowed) Assert.Equal("Account test", stored.Name);
    }

    /// <summary>Root maakt uitsluitend admins, admin uitsluitend users; niemand kan via de API een root-account maken.</summary>
    [Theory]
    [InlineData("root", "admin", 201)]
    [InlineData("root", "user", 403)]
    [InlineData("root", "root", 403)]
    [InlineData("admin", "user", 201)]
    [InlineData("admin", "admin", 403)]
    [InlineData("admin", "root", 403)]
    [InlineData("user", "user", 403)]
    [InlineData("user", "admin", 403)]
    [InlineData("user", "root", 403)]
    public async Task Create_OnlyAllowsManagedRole(string actorRole, string role, int status)
    {
        using var client = Client((await Seed(actorRole)).Key);
        var email = $"create-{Guid.NewGuid():N}@example.invalid";
        using var response = await client.PostAsJsonAsync("/api/v1/accounts", new { name = "Nieuw account", email, role });
        Assert.Equal(status, (int)response.StatusCode);
        await using var db = fixture.CreateContext();
        Assert.Equal(status == 201, await db.Accounts.AnyAsync(x => x.Email == email));
    }

    /// <summary>Een lijst bevat uitsluitend accounts uit de beheerscope, zonder sleutel- of lookuphashvelden.</summary>
    [Theory]
    [InlineData("root", "admin")]
    [InlineData("admin", "user")]
    public async Task List_FiltersByManagedAccountType(string actorRole, string expectedRole)
    {
        var target = await Seed(expectedRole);
        using var client = Client((await Seed(actorRole)).Key);
        using var response = await client.GetAsync("/api/v1/accounts?size=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(raw);
        var accounts = json.RootElement.EnumerateArray().ToArray();
        Assert.Contains(accounts, x => x.GetProperty("id").GetInt32() == target.Id);
        Assert.All(accounts, x => Assert.Equal(expectedRole, x.GetProperty("role").GetString()));
        Assert.DoesNotContain("key_hash", raw);
        Assert.DoesNotContain("email_lookup_hash", raw);
    }

    /// <summary>Een beheerder kan via PUT geen bestaand account naar een andere rol promoveren of verplaatsen.</summary>
    [Theory]
    [InlineData("root", "admin", "root")]
    [InlineData("root", "admin", "user")]
    [InlineData("admin", "user", "admin")]
    [InlineData("admin", "user", "root")]
    public async Task RoleChanges_AreForbiddenAndDoNotModifyTarget(string actorRole, string targetRole, string newRole)
    {
        var target = await Seed(targetRole);
        using var client = Client((await Seed(actorRole)).Key);
        using var response = await client.PutAsJsonAsync($"/api/v1/accounts/{target.Id}", new { name = "Ongewenst", email = target.Email, role = newRole, is_active = false });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using var db = fixture.CreateContext();
        var stored = await db.Accounts.FindAsync(target.Id);
        Assert.Equal(targetRole, stored!.Role);
        Assert.Equal("Account test", stored.Name);
        Assert.True(stored.IsActive);
    }

    /// <summary>Soft delete behoudt historie, trekt alle keys in, is herhaalbaar en maakt oude keys ook na heractiveren niet bruikbaar.</summary>
    [Fact]
    public async Task SoftDelete_PreservesIdentityAndRevokesAllKeysPermanently()
    {
        using var manager = Client((await Seed("admin")).Key);
        var email = $"lifecycle-{Guid.NewGuid():N}@example.invalid";
        using var create = await manager.PostAsJsonAsync("/api/v1/accounts", new { name = "Lifecycle user", email, role = "user" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var id = created.RootElement.GetProperty("id").GetInt32();
        // Compare persisted values: PostgreSQL stores microseconds, while .NET also has 100 ns ticks.
        using var persisted = await manager.GetAsync($"/api/v1/accounts/{id}");
        Assert.Equal(HttpStatusCode.OK, persisted.StatusCode);
        using var persistedJson = JsonDocument.Parse(await persisted.Content.ReadAsStringAsync());
        var timestamp = persistedJson.RootElement.GetProperty("created_at").GetDateTimeOffset();
        var secrets = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(i == 0 ? HttpMethod.Post : HttpMethod.Put,
                $"/api/v1/api_keys/{id}" + (i == 0 ? "" : "/replace"))
            {
                Content = JsonContent.Create(new { app = "Lifecycle", endpoint_access = new Dictionary<string, object>
                    { ["*"] = new Dictionary<string, bool> { ["GET"] = true } } })
            };
            using var key = await manager.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, key.StatusCode);
            using var body = JsonDocument.Parse(await key.Content.ReadAsStringAsync());
            secrets.Add(body.RootElement.GetProperty("api_key").GetString()!);
        }
        foreach (var secret in secrets.TakeLast(1))
        {
            using var client = Client(secret);
            using var before = await client.GetAsync("/api/v1/items");
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var deleted = await manager.DeleteAsync($"/api/v1/accounts/{id}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
        using var history = await manager.GetAsync($"/api/v1/accounts/{id}");
        using var historyJson = JsonDocument.Parse(await history.Content.ReadAsStringAsync());
        Assert.False(historyJson.RootElement.GetProperty("is_active").GetBoolean());
        Assert.Equal(timestamp, historyJson.RootElement.GetProperty("created_at").GetDateTimeOffset());
        await using (var db = fixture.CreateContext())
        {
            Assert.NotNull(await db.Accounts.FindAsync(id));
            var keys = await db.ApiKeys.Where(x => x.AccountId == id).ToListAsync();
            Assert.Equal(2, keys.Count);
            Assert.All(keys, x => Assert.False(x.IsActive));
        }
        using var newKeyWhileInactive = await manager.PostAsJsonAsync($"/api/v1/api_keys/{id}", new { app = "Inactive", endpoint_access = new Dictionary<string, object> { ["*"] = new Dictionary<string, bool> { ["GET"] = true } } });
        Assert.Equal(HttpStatusCode.Conflict, newKeyWhileInactive.StatusCode);
        using var restored = await manager.PutAsJsonAsync($"/api/v1/accounts/{id}", new { name = "Lifecycle user", email, role = "user", is_active = true });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        foreach (var secret in secrets)
        {
            using var client = Client(secret);
            using var after = await client.GetAsync("/api/v1/items");
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }
        using var duplicate = await manager.PostAsJsonAsync("/api/v1/accounts", new { name = "Duplicate", email = email.ToUpperInvariant(), role = "user" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    /// <summary>Een gelijktijdige sleuteluitgifte en verwijdering laten nooit een actieve sleutel bij het gedeactiveerde account achter.</summary>
    [Fact]
    public async Task ConcurrentDeleteAndKeyIssue_AreSerialized()
    {
        var user = await Seed("user");
        var admin = await Seed("admin");
        using var manager = Client(admin.Key);
        using var otherManager = Client(admin.Key);
        var issue = manager.PostAsJsonAsync($"/api/v1/api_keys/{user.Id}", new { app = "Concurrent", endpoint_access = new Dictionary<string, object> { ["*"] = new Dictionary<string, bool> { ["GET"] = true } } });
        var delete = otherManager.DeleteAsync($"/api/v1/accounts/{user.Id}");
        using var issued = await issue;
        using var deleted = await delete;
        Assert.Contains(issued.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using var db = fixture.CreateContext();
        Assert.False((await db.Accounts.FindAsync(user.Id))!.IsActive);
        Assert.All(await db.ApiKeys.Where(x => x.AccountId == user.Id).ToListAsync(), x => Assert.False(x.IsActive));
    }

    /// <summary>Sleutelbeheer mag de doelaccountbeperkingen niet omzeilen.</summary>
    [Theory]
    [InlineData("root", "user", 403)]
    [InlineData("root", "admin", 200)]
    [InlineData("admin", "root", 403)]
    [InlineData("admin", "admin", 403)]
    [InlineData("admin", "user", 200)]
    [InlineData("user", "user", 403)]
    public async Task KeyMetadata_RespectsAccountHierarchy(string actorRole, string targetRole, int status)
    {
        var target = await Seed(targetRole);
        using var client = Client((await Seed(actorRole)).Key);
        using var response = await client.GetAsync($"/api/v1/api_keys/{target.Id}");
        Assert.Equal(status, (int)response.StatusCode);
    }

    /// <summary>Ongeldige invoer geeft 400; onbekende IDs geven 404 zonder bestaande accounts te veranderen.</summary>
    [Fact]
    public async Task InvalidInputAndMissingAccounts_Return400Or404()
    {
        using var manager = Client((await Seed("admin")).Key);
        using var invalid = await manager.PostAsJsonAsync("/api/v1/accounts", new { name = " ", email = "invalid", role = "user" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var get = await manager.GetAsync("/api/v1/accounts/2147483647");
        using var put = await manager.PutAsJsonAsync("/api/v1/accounts/2147483647", new { name = "Unknown", email = "unknown@example.invalid", role = "user", is_active = true });
        using var delete = await manager.DeleteAsync("/api/v1/accounts/2147483647");
        Assert.All(new[] { get, put, delete }, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
    }

    private HttpClient Client(string key)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Remove("API_KEY");
        client.DefaultRequestHeaders.Add("API_KEY", key);
        return client;
    }

    private async Task<(int Id, string Key, string Email)> Seed(string role)
    {
        var secret = ApiKeySecrets.Generate();
        var account = new Account { Name = "Account test", Email = $"account-{Guid.NewGuid():N}@example.invalid", Role = role,
            ApiKeys = [new ApiKey { App = "Account test", KeyHash = ApiKeySecrets.Hash(secret), EndpointAccess = JsonDocument.Parse("""{"*":{"*":true}}""") }] };
        await using var db = fixture.CreateContext();
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return (account.Id, secret, account.Email);
    }
}
