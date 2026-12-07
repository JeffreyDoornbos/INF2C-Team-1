using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CargoHub.Api.Configuration;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using CargoHub.Api.Services.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace CargoHub.Api.IntegrationTests.Integration;

public sealed class EncryptedRbacTests
{
    [Fact]
    public async Task EncryptedAccounts_PreserveAuthenticationAndAuthorization()
    {
        string adminConnection =
            Environment.GetEnvironmentVariable("CARGOHUB_TEST_ADMIN_CONNECTION")
            ?? throw new InvalidOperationException(
                "GDPR integration test database is not configured.");

        var settings = new NpgsqlConnectionStringBuilder(adminConnection);

        bool isLocalGdprServer =
            settings.Host == "127.0.0.1" &&
            settings.Port == 55433 &&
            settings.Database == "postgres" &&
            settings.Username == "gdpr_test";

        bool isGitHubActionsServer =
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
            settings.Host == "localhost" &&
            settings.Port == 5432 &&
            settings.Database == "postgres" &&
            settings.Username == "cargohub_ci";

        if (!isLocalGdprServer && !isGitHubActionsServer)
        {
            throw new InvalidOperationException(
                "Encrypted RBAC tests require an approved test server.");
        }

        settings.Pooling = false;

        string databaseName =
            "cargohub_gdpr_rbac_" + Guid.NewGuid().ToString("N");

        var testSettings = new NpgsqlConnectionStringBuilder(
            settings.ConnectionString)
        {
            Database = databaseName
        };

        string connectionString = testSettings.ConnectionString;

        var encryptionService = new PiiEncryptionService(
            new PiiEncryptionOptions
            {
                ActiveKeyId = "rbac-test",
                Keys = new Dictionary<string, string>
                {
                    ["rbac-test"] = Convert.ToBase64String(
                        RandomNumberGenerator.GetBytes(32))
                }
            });

        var hashService = new EmailLookupHashService(
            Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(32)));

        string rootSecret = ApiKeySecrets.Generate();

        await using var admin =
            new NpgsqlConnection(settings.ConnectionString);

        await admin.OpenAsync();

        await using (var command = new NpgsqlCommand(
            $"CREATE DATABASE \"{databaseName}\"", admin))
        {
            await command.ExecuteNonQueryAsync();
        }

        try
        {
            var options = new DbContextOptionsBuilder<CargoHubDbContext>()
                .UseNpgsql(connectionString)
                .Options;

            // Apply the existing database migrations.
            await using (var schema = new CargoHubDbContext(options))
            {
                await schema.Database.MigrateAsync();
            }

            // Initialize the root account with encryption enabled.
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bootstrap:Root:Name"] = "GDPR Root",
                    ["Bootstrap:Root:Email"] = "root@example.invalid",
                    ["Bootstrap:Root:ApiKey"] = rootSecret
                })
                .Build();

            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                Assert.True(await RootBootstrap.InitializeAsync(db, config));
                Assert.False(await RootBootstrap.InitializeAsync(db, config));

                var root = await db.Accounts
                    .Include(x => x.ApiKeys)
                    .SingleAsync();

                Assert.Equal("root", root.Role);
                Assert.Equal("GDPR Root", root.Name);
                Assert.Equal("root@example.invalid", root.Email);
                Assert.Equal(
                    hashService.ComputeHash(root.Email),
                    root.EmailLookupHash);

                var key = Assert.Single(root.ApiKeys);

                Assert.Equal(
                    ApiKeySecrets.Hash(rootSecret),
                    key.KeyHash);
            }

            // Verify that the root account is encrypted in PostgreSQL.
            await using (var raw = new NpgsqlConnection(connectionString))
            {
                await raw.OpenAsync();

                await using var command = new NpgsqlCommand(
                    "SELECT name, email, email_lookup_hash FROM public.account",
                    raw);

                await using var reader = await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());
                Assert.StartsWith("v1:rbac-test:", reader.GetString(0));
                Assert.StartsWith("v1:rbac-test:", reader.GetString(1));
                Assert.Equal(
                    hashService.ComputeHash("root@example.invalid"),
                    reader.GetString(2));
            }

            // Start the real API with isolated encryption services.
            await using var factory = new EncryptedApiFactory(
                connectionString, encryptionService, hashService);

            using var rootClient = factory.CreateClient();

            rootClient.DefaultRequestHeaders.Add(
                "API_KEY", rootSecret);

            // Root can authenticate and access account management.
            using var rootResponse =
                await rootClient.GetAsync("/api/v1/accounts");

            Assert.Equal(HttpStatusCode.OK, rootResponse.StatusCode);

            string rootBody =
                await rootResponse.Content.ReadAsStringAsync();

            Assert.DoesNotContain("root@example.invalid", rootBody); // Root-lijst toont uitsluitend admins.
            Assert.DoesNotContain("email_lookup_hash", rootBody);
            Assert.DoesNotContain(rootSecret, rootBody);

            // Create an encrypted admin account.
            string adminSecret = ApiKeySecrets.Generate();

            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                db.Accounts.Add(new Account
                {
                    Name = "GDPR Admin",
                    Email = "admin@example.invalid",
                    Role = "admin",
                    ApiKeys =
                    [
                        new ApiKey
                        {
                            App = "GDPR admin test",
                            KeyHash = ApiKeySecrets.Hash(adminSecret),
                            EndpointAccess = JsonDocument.Parse(
                                """{"*":{"*":true}}""")
                        }
                    ]
                });

                await db.SaveChangesAsync();
            }

            using var adminClient = factory.CreateClient();

            adminClient.DefaultRequestHeaders.Add(
                "API_KEY", adminSecret);

            // Create a user account through the API.
            const string userEmail = "user@example.invalid";

            using var created = await adminClient.PostAsJsonAsync(
                "/api/v1/accounts",
                new
                {
                    name = "GDPR User",
                    email = userEmail,
                    role = "user"
                });

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            string createdBody = await created.Content.ReadAsStringAsync();

            Assert.DoesNotContain("email_lookup_hash", createdBody);

            using var createdJson = JsonDocument.Parse(createdBody);

            int userId = createdJson.RootElement
                .GetProperty("id").GetInt32();

            Assert.Equal(
                userEmail,
                createdJson.RootElement.GetProperty("email").GetString());

            // Reject duplicate emails regardless of letter casing.
            using var duplicate = await adminClient.PostAsJsonAsync(
                "/api/v1/accounts",
                new
                {
                    name = "Duplicate User",
                    email = userEmail.ToUpperInvariant(),
                    role = "user"
                });

            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

            // Update the user's personal data.
            const string updatedEmail = "updated@example.invalid";

            using var updated = await adminClient.PutAsJsonAsync(
                $"/api/v1/accounts/{userId}",
                new
                {
                    name = "Updated GDPR User",
                    email = updatedEmail,
                    role = "user",
                    is_active = true
                });

            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

            // Verify the updated email hash and decrypted values.
            await using (var db = new CargoHubDbContext(
                options, encryptionService, hashService))
            {
                var user = await db.Accounts
                    .AsNoTracking()
                    .SingleAsync(x => x.Id == userId);

                Assert.Equal("Updated GDPR User", user.Name);
                Assert.Equal(updatedEmail, user.Email);
                Assert.Equal(
                    hashService.ComputeHash(updatedEmail),
                    user.EmailLookupHash);
            }

            // Verify encrypted storage after the API update.
            await using (var raw = new NpgsqlConnection(connectionString))
            {
                await raw.OpenAsync();

                await using var command = new NpgsqlCommand(
                    """
                    SELECT name, email, email_lookup_hash
                    FROM public.account
                    WHERE id = @id
                    """,
                    raw);

                command.Parameters.AddWithValue("id", userId);

                await using var reader = await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());

                Assert.StartsWith("v1:rbac-test:", reader.GetString(0));
                Assert.StartsWith("v1:rbac-test:", reader.GetString(1));

                Assert.Equal(
                    "Updated GDPR User",
                    encryptionService.Decrypt(
                        reader.GetString(0), "account.name"));

                Assert.Equal(
                    updatedEmail,
                    encryptionService.Decrypt(
                        reader.GetString(1), "account.email"));

                Assert.Equal(
                    hashService.ComputeHash(updatedEmail),
                    reader.GetString(2));
            }

            // Create API credentials for the encrypted user.
            using var keyResponse = await adminClient.PostAsJsonAsync(
                $"/api/v1/api_keys/{userId}",
                new
                {
                    app = "GDPR integration test",
                    endpoint_access = new Dictionary<string, object>
                    {
                        ["items"] = new Dictionary<string, bool>
                        {
                            ["GET"] = true
                        }
                    }
                });

            Assert.Equal(HttpStatusCode.Created, keyResponse.StatusCode);
            Assert.True(keyResponse.Headers.CacheControl?.NoStore == true);

            using var keyJson = JsonDocument.Parse(
                await keyResponse.Content.ReadAsStringAsync());

            string userSecret = keyJson.RootElement
                .GetProperty("api_key").GetString()!;

            using var userClient = factory.CreateClient();

            userClient.DefaultRequestHeaders.Add(
                "API_KEY", userSecret);

            // User can auithenticate and read permitted resource
            using var allowed = await userClient.GetAsync("/api/v1/items");

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

            // User cant access account management.
            using var forbidden = await userClient.GetAsync("/api/v1/accounts");

            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            // User cant write business data.
            using var deniedWrite = await userClient.PostAsJsonAsync(
                "/api/v1/item_groups",
                new
                {
                    id = 900001,
                    name = "Denied",
                    description = "GDPR test"
                });

            Assert.Equal(HttpStatusCode.Forbidden, deniedWrite.StatusCode);

            using var adminRead =
                await adminClient.GetAsync("/api/v1/items");

            Assert.Equal(HttpStatusCode.OK, adminRead.StatusCode);

            using var adminWrite = await adminClient.PostAsJsonAsync(
                "/api/v1/item_groups",
                new
                {
                    id = 900002,
                    name = "GDPR Admin Group",
                    description = "GDPR test"
                });

            Assert.Equal(HttpStatusCode.Created, adminWrite.StatusCode);

            using var adminManagement =
                await adminClient.GetAsync("/api/v1/accounts");

            Assert.Equal(HttpStatusCode.OK, adminManagement.StatusCode);

            // Requests without API key are unauthorized.
            using var anonymousClient = factory.CreateClient();

            using var unauthorized =
                await anonymousClient.GetAsync("/api/v1/accounts");

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                unauthorized.StatusCode);

            // Disable encrypted user account.
            using var disabled = await adminClient.PutAsJsonAsync(
                $"/api/v1/accounts/{userId}",
                new
                {
                    name = "Updated GDPR User",
                    email = updatedEmail,
                    role = "user",
                    is_active = false
                });

            Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);

            // Disabled accounts must lose API access immediately.
            using var inactive =
                await userClient.GetAsync("/api/v1/items");

            Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);

            // Check that account responses do not expose hashes or keys.
            using var accounts =
                await adminClient.GetAsync("/api/v1/accounts");

            Assert.Equal(HttpStatusCode.OK, accounts.StatusCode);

            string accountsBody =
                await accounts.Content.ReadAsStringAsync();

            Assert.DoesNotContain("email_lookup_hash", accountsBody);
            Assert.DoesNotContain(
                hashService.ComputeHash(updatedEmail), accountsBody);
            Assert.DoesNotContain(userSecret, accountsBody);
            Assert.DoesNotContain(rootSecret, accountsBody);
            Assert.DoesNotContain(adminSecret, accountsBody);
        }
        finally
        {
            // Remove only the temporary database created by this test.
            await using var command = new NpgsqlCommand(
                $"DROP DATABASE \"{databaseName}\" WITH (FORCE)",
                admin);

            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class EncryptedApiFactory(
        string connectionString,
        IPiiEncryptionService encryptionService,
        EmailLookupHashService hashService)
        : WebApplicationFactory<CargoHubDbContext>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Api:Version", "v1");
            builder.UseSetting("Swagger:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<CargoHubDbContext>();
                services.RemoveAll<DbContextOptions<CargoHubDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CargoHubDbContext>>();

                services.RemoveAll<IPiiEncryptionService>();
                services.RemoveAll<EmailLookupHashService>();

                services.AddSingleton<IPiiEncryptionService>(
                    encryptionService);

                services.AddSingleton(hashService);

                services.AddDbContext<CargoHubDbContext>(options =>
                    options.UseNpgsql(connectionString));
            });
        }
    }
}
