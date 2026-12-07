using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>Test echte HTTP-authenticatie, alle rollen, sleutelbeperkingen en accountbeheer tegen PostgreSQL.</summary>
[Collection("PostgreSQL API")]
public sealed class RbacTests(PostgresFixture fixture)
{
    /// <summary>Alle hoofdresources zijn beschermd; geen controller kan authenticatie overslaan.</summary>
    [Theory]
    [InlineData("warehouses")]
    [InlineData("locations")]
    [InlineData("items")]
    [InlineData("inventories")]
    [InlineData("clients")]
    [InlineData("suppliers")]
    [InlineData("orders")]
    [InlineData("shipments")]
    [InlineData("transfers")]
    [InlineData("item_groups")]
    [InlineData("item_lines")]
    [InlineData("item_types")]
    [InlineData("accounts")]
    [InlineData("api_keys/1")]
    public async Task MissingKey_Returns401ForEveryResource(string resource)
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, authenticated: false);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/" + resource);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>Ongeldige, dubbele en ingetrokken sleutels en inactieve accounts krijgen 401.</summary>
    [Theory]
    [InlineData("invalid")]
    [InlineData("duplicate")]
    [InlineData("revoked")]
    [InlineData("inactive")]
    [InlineData("query-only")]
    public async Task InvalidCredentials_Return401(string mode)
    {
        var secret = await Seed("user", keyActive: mode != "revoked", accountActive: mode != "inactive");
        await using var factory = new ApiFactory(fixture.ConnectionString, authenticated: false);
        using var client = factory.CreateClient();
        if (mode != "query-only") client.DefaultRequestHeaders.Add("API_KEY", mode == "invalid" ? "incorrect" : secret);
        if (mode == "duplicate") client.DefaultRequestHeaders.Add("API_KEY", secret);
        using var response = await client.GetAsync("/api/v1/items" + (mode == "query-only" ? "?api_key=" + secret : ""));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(secret, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Root en admin mogen schrijven; user mag lezen maar geen rechten uitbreiden via eigen headers/body.</summary>
    [Theory]
    [InlineData("root", 201, 200)]
    [InlineData("admin", 201, 200)]
    [InlineData("user", 403, 403)]
    public async Task Roles_EnforceBusinessAndManagementBoundaries(string role, int writeStatus, int managementStatus)
    {
        var secret = await Seed(role);
        await using var factory = new ApiFactory(fixture.ConnectionString, authenticated: false);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("API_KEY", secret);
        client.DefaultRequestHeaders.Add("X-Role", "root");
        using var read = await client.GetAsync("/api/v1/item_groups");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var write = await client.PostAsJsonAsync("/api/v1/item_groups", new { id = role == "root" ? 2000000100 : 2000000101,
            name = "RBAC " + Guid.NewGuid(), description = "test" });
        Assert.Equal(writeStatus, (int)write.StatusCode);
        using var management = await client.GetAsync("/api/v1/accounts");
        Assert.Equal(managementStatus, (int)management.StatusCode);
        using var createAccount = await client.PostAsJsonAsync("/api/v1/accounts", new { name = "Escalation test", email = $"{Guid.NewGuid():N}@example.invalid", role = "root" });
        Assert.Equal(403, (int)createAccount.StatusCode);
    }

    /// <summary>Een sleutel met alleen leesrecht kan zelfs bij een root-account niet schrijven of andere resources lezen.</summary>
    [Fact]
    public async Task LimitedRootKey_CannotBypassScope()
    {
        var secret = await Seed("root", """{"item_groups":{"GET":true}}""");
        await using var factory = new ApiFactory(fixture.ConnectionString, authenticated: false);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("API_KEY", secret);
        using var read = await client.GetAsync("/api/v1/item_groups");
        using var denied = await client.GetAsync("/api/v1/items");
        using var write = await client.PostAsJsonAsync("/api/v1/item_groups", new { name = "Denied", description = "test" });
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    /// <summary>Root kan admins met meerdere sleutels beheren; metadata en intrekking lekken geen secrets.</summary>
    [Fact]
    public async Task AccountAndKeys_CompleteLifecycleWithoutLeakingSecrets()
    {
        using var manager = fixture.Factory.CreateClient();
        manager.DefaultRequestHeaders.Remove("API_KEY");
        manager.DefaultRequestHeaders.Add("API_KEY", PostgresFixture.RootApiKey);
        var email = $"rbac-{Guid.NewGuid():N}@example.invalid";
        using var created = await manager.PostAsJsonAsync("/api/v1/accounts", new { name = "RBAC admin", email, role = "admin" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var account = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = account.RootElement.GetProperty("id").GetInt32();
        var keys = new List<(int Id, string Secret)>();
        for (var i = 0; i < 2; i++)
        {
            using var response = await manager.PostAsJsonAsync($"/api/v1/api_keys/{id}", new
            {
                app = "RBAC client " + i,
                endpoint_access = new Dictionary<string, object> { ["items"] = new Dictionary<string, bool> { ["GET"] = true } }
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(body.RootElement.GetProperty("endpoint_access").GetProperty("items").GetProperty("GET").GetBoolean());
            keys.Add((body.RootElement.GetProperty("id").GetInt32(), body.RootElement.GetProperty("api_key").GetString()!));
        }
        using var metadata = await manager.GetAsync($"/api/v1/api_keys/{id}");
        var metadataText = await metadata.Content.ReadAsStringAsync();
        await using (var db = fixture.CreateContext())
        {
            foreach (var key in keys)
            {
                var stored = await db.ApiKeys.FindAsync(key.Id);
                Assert.Equal(ApiKeySecrets.Hash(key.Secret), stored!.KeyHash);
                Assert.DoesNotContain(key.Secret, metadataText);
                Assert.DoesNotContain(stored.KeyHash, metadataText);
            }
        }
        using var revoked = await manager.DeleteAsync($"/api/v1/api_keys/{keys[0].Id}");
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        await using var factory = new ApiFactory(fixture.ConnectionString, authenticated: false);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("API_KEY", keys[0].Secret);
        using var denied = await client.GetAsync("/api/v1/items");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        client.DefaultRequestHeaders.Remove("API_KEY");
        client.DefaultRequestHeaders.Add("API_KEY", keys[1].Secret);
        using var allowed = await client.GetAsync("/api/v1/items");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        using var disabled = await manager.PutAsJsonAsync($"/api/v1/accounts/{id}", new { name = "RBAC admin", email, role = "admin", is_active = false });
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var inactive = await client.GetAsync("/api/v1/items");
        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
    }

    /// <summary>Databaseconstraints dwingen unieke genormaliseerde e-mailadressen en geldige rollen af.</summary>
    [Fact]
    public async Task Management_RejectsInvalidRolesDuplicateEmailAndScopes()
    {
        var email = $"unique-{Guid.NewGuid():N}@example.invalid";
        using var first = await fixture.Client.PostAsJsonAsync("/api/v1/accounts", new { name = "test", email, role = "admin" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var duplicate = await fixture.Client.PostAsJsonAsync("/api/v1/accounts", new { name = "test", email = email.ToUpperInvariant(), role = "admin" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var badRole = await fixture.Client.PostAsJsonAsync("/api/v1/accounts", new { name = "test", email = "invalid@example.invalid", role = "superuser" });
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
        using var badScope = await fixture.Client.PostAsJsonAsync("/api/v1/api_keys/1", new { app = "test", endpoint_access = new { unknown = new { GET = true } } });
        Assert.Equal(HttpStatusCode.BadRequest, badScope.StatusCode);
        using var selfRevoke = await fixture.Client.DeleteAsync("/api/v1/api_keys/1");
        Assert.Equal(HttpStatusCode.Conflict, selfRevoke.StatusCode);
        using var rootUpdate = await fixture.Client.PutAsJsonAsync("/api/v1/accounts/1", new { name = "test", email = "root@example.invalid", role = "user", is_active = false });
        Assert.Equal(HttpStatusCode.Forbidden, rootUpdate.StatusCode);
    }

    /// <summary>Een geldige root-sleutel werkt ook onder V2; de documentatie vraagt expliciet om API_KEY.</summary>
    [Fact]
    public async Task V2_UsesSameAuthorizationAndDocumentsAllControllerOperations()
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, apiVersion: "v2", swaggerPrefix: "api/v2/swagger", authenticated: false);
        using var client = factory.CreateClient();
        using var denied = await client.GetAsync("/api/v2/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        client.DefaultRequestHeaders.Add("API_KEY", PostgresFixture.RootApiKey);
        using var allowed = await client.GetAsync("/api/v2/accounts");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        using var swagger = await client.GetAsync("/api/v2/swagger/v2/swagger.json");
        using var json = JsonDocument.Parse(await swagger.Content.ReadAsStringAsync());
        Assert.Equal("API_KEY", json.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey").GetProperty("name").GetString());
        foreach (var path in json.RootElement.GetProperty("paths").EnumerateObject())
        foreach (var operation in path.Value.EnumerateObject().Where(x => new[] { "get", "post", "put", "delete", "patch" }.Contains(x.Name)))
        {
            Assert.True(operation.Value.GetProperty("responses").TryGetProperty("401", out _));
            Assert.True(operation.Value.GetProperty("responses").TryGetProperty("403", out _));
            Assert.NotEqual(0, operation.Value.GetProperty("security").GetArrayLength());
            Assert.True(operation.Value.GetProperty("security")[0].TryGetProperty("ApiKey", out _));
        }
    }

    private async Task<string> Seed(string role, string scope = """{"*":{"*":true}}""", bool keyActive = true, bool accountActive = true)
    {
        var secret = ApiKeySecrets.Generate();
        await using var db = fixture.CreateContext();
        db.Accounts.Add(new Account
        {
            Name = "RBAC fixture", Email = $"rbac-{Guid.NewGuid():N}@example.invalid", Role = role, IsActive = accountActive,
            ApiKeys = [new ApiKey { App = "RBAC fixture", KeyHash = ApiKeySecrets.Hash(secret),
                IsActive = keyActive, EndpointAccess = JsonDocument.Parse(scope) }]
        });
        await db.SaveChangesAsync();
        return secret;
    }
}
