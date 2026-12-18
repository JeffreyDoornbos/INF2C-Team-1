using System.Net;
using System.Text.Json;
using CargoHub.Api.Domain;
using CargoHub.Api.IntegrationTests.Infrastructure;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CargoHub.Api.IntegrationTests.Integration;

[Collection("PostgreSQL API")]
public sealed class ResourceProtectionTests(PostgresFixture fixture)
{
    private const string Items = "/api/v1/items";

    private WebApplicationFactory<CargoHub.Api.Data.CargoHubDbContext> CreateHost(
        int limit = 3, int seconds = 60, int ingress = 100) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:PermitLimit", limit.ToString());
            builder.UseSetting("RateLimiting:WindowSeconds", seconds.ToString());
            builder.UseSetting("RateLimiting:IngressPermitLimit", ingress.ToString());
            builder.UseSetting("RateLimiting:IngressWindowSeconds", "60");
        });

    private static async Task<HttpStatusCode> GetStatus(HttpClient client, string path = Items)
    {
        using var response = await client.GetAsync(path);
        return response.StatusCode;
    }

    [Fact]
    public async Task Requests_RespectBoundaryAndReturn429()
    {
        await using var host = CreateHost();
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
        using var response = await client.GetAsync(Items);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Capacity_RecoversAfterWindow()
    {
        await using var host = CreateHost(limit: 1, seconds: 3);
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
        using var rejected = await client.GetAsync(Items);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
    }

    [Fact]
    public async Task ConcurrentRequests_DoNotExceedCapacity()
    {
        await using var host = CreateHost(limit: 5);
        using var client = host.CreateClient();
        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => GetStatus(client)));
        Assert.Equal(5, results.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(15, results.Count(status => status == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task DifferentKeys_HaveSeparateBudgets()
    {
        var secret = ApiKeySecrets.Generate();
        await using (var db = fixture.CreateContext())
        {
            db.Accounts.Add(new Account
            {
                Name = "Rate limit fixture", Email = $"rate-{Guid.NewGuid():N}@example.invalid",
                Role = "user", IsActive = true,
                ApiKeys = [new ApiKey { App = "Rate limit fixture", KeyHash = ApiKeySecrets.Hash(secret),
                    IsActive = true, EndpointAccess = JsonDocument.Parse("""{"*":{"*":true}}""") }]
            });
            await db.SaveChangesAsync();
        }
        await using var host = CreateHost(limit: 1);
        using var first = host.CreateClient();
        using var second = host.CreateClient();
        second.DefaultRequestHeaders.Remove("API_KEY");
        second.DefaultRequestHeaders.Add("API_KEY", secret);
        Assert.Equal(HttpStatusCode.OK, await GetStatus(first));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetStatus(first));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(second));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetStatus(second));
    }

    [Fact]
    public async Task InvalidAndMissingKeys_ConsumeSharedIngressBudget()
    {
        await using var host = CreateHost(ingress: 3);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Remove("API_KEY");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatus(client));
        client.DefaultRequestHeaders.Add("API_KEY", "invalid-test-key-a");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatus(client));
        client.DefaultRequestHeaders.Remove("API_KEY");
        client.DefaultRequestHeaders.Add("API_KEY", "invalid-test-key-b");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatus(client));
        client.DefaultRequestHeaders.Remove("API_KEY");
        client.DefaultRequestHeaders.Add("API_KEY", PostgresFixture.RootApiKey);
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetStatus(client));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client, "/api/v1/health"));
    }

    [Fact]
    public async Task ProtectedEndpoints_ShareBudgetButHealthIsExempt()
    {
        await using var host = CreateHost(limit: 2);
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client, "/api/v1/health"));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client, "/api/v1/item_groups"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetStatus(client));
        Assert.Equal(HttpStatusCode.OK, await GetStatus(client, "/api/v1/health"));
    }
}
