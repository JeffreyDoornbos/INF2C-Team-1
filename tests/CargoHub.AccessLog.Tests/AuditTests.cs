using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using CargoHub.Api.AccessLogging;
using CargoHub.Api.Auditing;
using CargoHub.Api.Controllers;
using CargoHub.Api.Routing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CargoHub.AccessLog.Tests;

public sealed class AuditTests
{
    private const string Period = "from=2026-12-01T00:00:00Z&to=2026-12-02T23:59:59Z";

    [Theory]
    [InlineData(null, 401)]
    [InlineData("admin", 403)]
    [InlineData("user", 403)]
    [InlineData("root", 200)]
    public async Task OnlyVerifiedRootCanRead(string? role, int expected)
    {
        await using var h = await Host.Start();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/access/audits?" + Period);
        if (role is not null) request.Headers.Add("Test-Role", role);
        using var response = await h.Client.SendAsync(request);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task RoleHeaderAndAnonymousRoleClaimDoNotAuthorize()
    {
        await using var h = await Host.Start();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/access/audits?" + Period);
        request.Headers.Add("Role", "root");
        request.Headers.Add("Test-Anonymous-Root", "yes");
        using var response = await h.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("from=2026-12-01&to=2026-12-02")]
    [InlineData("from=2026-12-01T00:00:00&to=2026-12-02T00:00:00Z")]
    [InlineData("from=2026-12-03T00:00:00Z&to=2026-12-02T00:00:00Z")]
    [InlineData("from=2026-01-01T00:00:00Z&to=2026-12-02T00:00:00Z")]
    [InlineData(Period + "&page=0")]
    [InlineData(Period + "&size=201")]
    [InlineData(Period + "&size=-1")]
    [InlineData(Period + "&page=1&page=2")]
    [InlineData(Period + "&directory=/etc")]
    [InlineData(Period + "&sort=sideways")]
    [InlineData(Period + "&sortBy=password")]
    public async Task InvalidQueriesReturn400(string query)
    {
        await using var h = await Host.Start();
        using var response = await h.RootGet(query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task InclusiveUtcPeriodMergesSlotsAndPaginatesInStableOrder()
    {
        await using var h = await Host.Start();
        await h.Write(h.Local, Record("2026-12-01T00:00:00.000Z", "b"), Record("2026-12-01T12:00:00.000Z", "c"));
        await h.Write(h.Peer, Record("2026-12-01T00:00:00.000Z", "a"), Record("2026-12-01T12:00:00.001Z", "excluded"));
        var period = "from=2026-12-01T01:00:00%2B01:00&to=2026-12-01T12:00:00Z&size=2";
        using var first = await h.RootGet(period);
        var page = JsonDocument.Parse(await first.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(3, page.GetProperty("total_count").GetInt32());
        Assert.Equal(2, page.GetProperty("total_pages").GetInt32());
        Assert.Equal(new[] { "a", "b" }, page.GetProperty("data").EnumerateArray().Select(r => r.GetProperty("request_id").GetString()));
        using var last = await h.RootGet(period + "&page=2");
        var lastPage = JsonDocument.Parse(await last.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("c", Assert.Single(lastPage.GetProperty("data").EnumerateArray()).GetProperty("request_id").GetString());
        using var beyond = await h.RootGet(period + "&page=2147483647");
        Assert.Empty(JsonDocument.Parse(await beyond.Content.ReadAsStringAsync()).RootElement.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task SortingByRequestIdSupportsAscendingAndDescending()
    {
        await using var h = await Host.Start();

        await h.Write(h.Local,
            Record("2026-12-01T10:00:00.000Z", "b"),
            Record("2026-12-01T11:00:00.000Z", "c"),
            Record("2026-12-01T12:00:00.000Z", "a"));

        using var ascending = await h.RootGet(
            Period + "&sort=asc&sortBy=requestId");

        var ascendingPage = JsonDocument.Parse(
            await ascending.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(
            new[] { "a", "b", "c" },
            ascendingPage.GetProperty("data")
                .EnumerateArray()
                .Select(r => r.GetProperty("request_id").GetString()));

        using var descending = await h.RootGet(
            Period + "&sort=desc&sortBy=requestId");

        var descendingPage = JsonDocument.Parse(
            await descending.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(
            new[] { "c", "b", "a" },
            descendingPage.GetProperty("data")
                .EnumerateArray()
                .Select(r => r.GetProperty("request_id").GetString()));
    }

    [Fact]
    public async Task EmptyPeriodReturnsMetadata()
    {
        await using var h = await Host.Start();
        using var response = await h.RootGet(Period);
        var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Empty(page.GetProperty("data").EnumerateArray());
        Assert.Equal(0, page.GetProperty("total_count").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("size").GetInt32());
    }

    [Theory]
    [InlineData("{\"password\":\"DO_NOT_RETURN\"}\n")]
    [InlineData("{\"partial\":")]
    public async Task CorruptOrUnapprovedRecordsFailClosedWithoutEcho(string contents)
    {
        await using var h = await Host.Start();
        await File.WriteAllTextAsync(Path.Combine(h.Local, "access-01-12-2026.log"), contents);
        using var response = await h.RootGet(Period);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("DO_NOT_RETURN", body);
        Assert.DoesNotContain(h.Local, body);
    }

    [Fact]
    public async Task MissingPeerIsUnavailableRatherThanIncompleteSuccess()
    {
        await using var h = await Host.Start();
        Directory.Delete(h.Peer);
        using var response = await h.RootGet(Period);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ByteScanLimitIsEnforced()
    {
        await using var h = await Host.Start();
        using (var file = File.Create(Path.Combine(h.Local, "access-01-12-2026.log"))) file.SetLength(32L * 1024 * 1024 + 1);
        using var response = await h.RootGet(Period);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("root-test-key", 200)]
    [InlineData("admin-test-key", 403)]
    [InlineData("user-test-key", 403)]
    [InlineData("limited-root-key", 403)]
    [InlineData("revoked-root-key", 401)]
    [InlineData("unknown-key", 401)]
    [InlineData(null, 401)]
    public async Task RealApiKeyHandlerAndCentralPolicyProtectAudit(string? key, int expected)
    {
        await using var h = await Host.Start(realAuth: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/access/audits?" + Period);
        if (key is not null) request.Headers.Add("API_KEY", key);
        using var response = await h.Client.SendAsync(request);
        Assert.Equal(expected, (int)response.StatusCode);
    }

    private static AccessLogRecord Record(string timestamp, string id) =>
        new(timestamp, id, "GET", "/api/v2/items", -1, ["undefined"], 200, "request_completed", 1.25);

    private sealed class Host(WebApplication app, HttpClient client, string folder) : IAsyncDisposable
    {
        public HttpClient Client => client;
        public string Local => Path.Combine(folder, "local");
        public string Peer => Path.Combine(folder, "peer");
        public static async Task<Host> Start(bool realAuth = false)
        {
            var folder = Path.Combine(Path.GetTempPath(), "audit-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "local"));
            Directory.CreateDirectory(Path.Combine(folder, "peer"));
            var b = WebApplication.CreateBuilder();
            b.Logging.ClearProviders();
            b.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            b.Services.AddControllers(o => o.Conventions.Add(new ApiVersionRouteConvention("v2")))
                .AddApplicationPart(typeof(AccessAuditsController).Assembly)
                .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
            b.Services.Configure<AccessLogOptions>(o => o.Directory = Path.Combine(folder, "local"));
            b.Services.Configure<AuditOptions>(o => o.AdditionalDirectories = [Path.Combine(folder, "peer")]);
            b.Services.AddSingleton<AuditLogReader>();
            if (realAuth)
            {
                // Share one store name across request scopes.
                var store = Guid.NewGuid().ToString("N");
                b.Services.AddDbContext<CargoHubDbContext>(o => o.UseInMemoryDatabase(store));
                b.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { });
                b.Services.AddAuthorization(o => o.AddPolicy(AccessRules.Policy,
                    policy => policy.RequireAuthenticatedUser().AddRequirements(new CargoHubAccessRequirement())));
                b.Services.AddSingleton<IAuthorizationHandler, CargoHubAccessHandler>();
            }
            var app = b.Build();
            if (realAuth)
            {
                await using var scope = app.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
                var root = new Account { Id = 1, Name = "test", Email = "root@example.invalid", Role = "root" };
                var admin = new Account { Id = 2, Name = "test", Email = "admin@example.invalid", Role = "admin" };
                var user = new Account { Id = 3, Name = "test", Email = "user@example.invalid", Role = "user" };
                db.Accounts.AddRange(root, admin, user);
                var keys = new[] { ("root-test-key",root,true,true), ("admin-test-key",admin,true,true),
                    ("user-test-key",user,true,true), ("limited-root-key",root,false,true), ("revoked-root-key",root,true,false) };
                for (var i = 0; i < keys.Length; i++)
                {
                    var (key, account, allow, active) = keys[i];
                    db.ApiKeys.Add(new ApiKey { Id = i + 1, Account = account, AccountId = account.Id,
                        KeyHash = ApiKeySecrets.Hash(key), App = "tests", IsActive = active,
                        EndpointAccess = JsonDocument.Parse(allow ? "{\"access\":{\"GET\":true}}" : "{}") });
                }
                await db.SaveChangesAsync();
            }
            if (!realAuth) app.Use(async (context, next) =>
            {
                // Test-only identity injection. This middleware is never registered in Program.cs.
                if (context.Request.Headers.TryGetValue("Test-Role", out var role))
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42"),
                        new Claim(ClaimTypes.Role, role.ToString())], "TestOnly"));
                else if (context.Request.Headers.ContainsKey("Test-Anonymous-Root"))
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "root")]));
                await next(context);
            });
            if (realAuth)
            {
                app.UseAuthentication(); app.UseAuthorization();
                app.MapControllers().RequireAuthorization(AccessRules.Policy);
            }
            else app.MapControllers();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new(app, new HttpClient { BaseAddress = new Uri(address) }, folder);
        }
        public Task Write(string directory, params AccessLogRecord[] rows) => File.WriteAllTextAsync(
            Path.Combine(directory, "access-01-12-2026.log"), string.Join('\n', rows.Select(r => JsonSerializer.Serialize(r))) + "\n");
        public async Task<HttpResponseMessage> RootGet(string query)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/access/audits?" + query);
            request.Headers.Add("Test-Role", "root");
            return await client.SendAsync(request);
        }
        public async ValueTask DisposeAsync()
        {
            client.Dispose(); await app.StopAsync(); await app.DisposeAsync(); Directory.Delete(folder, true);
        }
    }
}
