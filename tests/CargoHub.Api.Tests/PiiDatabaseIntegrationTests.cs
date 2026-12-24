using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Contracts;
using CargoHub.Api.Services;
using CargoHub.Api.Services.Security;
using CargoHub.Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CargoHub.Api.Tests;

//Skip database tests when no dedicated test connection is configured.
public sealed class PiiDatabaseFactAttribute : FactAttribute
{
    public PiiDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("GDPR_TEST_CONNECTION")))
        {
            Skip = "GDPR test database is not configured.";
        }
    }
}

public class PiiDatabaseIntegrationTests
{
    private static string GetConnectionString()
    {
        string connection =
            Environment.GetEnvironmentVariable("GDPR_TEST_CONNECTION")
            ?? throw new InvalidOperationException(
                "GDPR test connection is missing.");

        var settings = new NpgsqlConnectionStringBuilder(connection);

        // Prevent tests from modifying the regular CargoHub database.
        if (settings.Host != "127.0.0.1" ||
            settings.Port != 55433 ||
            settings.Database != "cargohub_gdpr_test" ||
            settings.Username != "gdpr_test")
        {
            throw new InvalidOperationException(
                "Only the dedicated GDPR test database is allowed.");
        }

        return connection;
    }

    private static PiiEncryptionService CreateService()
    {
        var options = new PiiEncryptionOptions
        {
            ActiveKeyId = "test-key",

            Keys = new Dictionary<string, string>
            {
                {
                    "test-key",
                    Convert.ToBase64String(
                        RandomNumberGenerator.GetBytes(32))
                }
            }
        };

        return new PiiEncryptionService(options);
    }

    private static EmailLookupHashService CreateEmailLookupHashService()
    {
        byte[] key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        return new EmailLookupHashService(Convert.ToBase64String(key));
    }

    [PiiDatabaseFact]
    public async Task ClientPersonalData_IsEncryptedInPostgreSql()
    {
        string connectionString = GetConnectionString();

        var service = CreateService();

        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        var client = new Client
        {
            Name = "GDPR Test Company",
            Address = "Voorbeeldstraat 12",
            City = "Rotterdam",
            ZipCode = "1234 AB",
            Province = "Zuid-Holland",
            Country = "Nederland",
            ContactName = "Emma Jansen",
            ContactPhone = "0612345678",
            ContactEmail = "emma@example.com",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        // Create the schema and save a fictional client.
        await using (var context =
            new CargoHubDbContext(options, service))
        {
            await context.Database.EnsureCreatedAsync();

            context.Clients.Add(client);
            await context.SaveChangesAsync();
        }

        var expectedValues = new Dictionary<string, string>
        {
            { "name", client.Name },
            { "address", client.Address },
            { "city", client.City },
            { "zip_code", client.ZipCode },
            { "province", client.Province },
            { "country", client.Country },
            { "contact_name", client.ContactName },
            { "contact_phone", client.ContactPhone },
            { "contact_email", client.ContactEmail }
        };

        try
        {
            // Read directly from PostgreSQL bypassing EF Core.
            await using (var connection =
                new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();

                const string sql = """
                    SELECT name, address, city, zip_code,
                           province, country, contact_name,
                           contact_phone, contact_email
                    FROM client
                    WHERE id = @id
                    """;

                await using var command =
                    new NpgsqlCommand(sql, connection);

                command.Parameters.AddWithValue("id", client.Id);

                await using var reader =
                    await command.ExecuteReaderAsync();

                Assert.True(await reader.ReadAsync());

                foreach (var entry in expectedValues)
                {
                    string storedValue = reader.GetString(
                        reader.GetOrdinal(entry.Key));

                    // PostgreSQL must contain ciphertext.
                    Assert.NotEqual(entry.Value, storedValue);

                    Assert.StartsWith(
                        "v1:test-key:", storedValue);

                    // Verify that the ciphertext is valid.
                    Assert.Equal(
                        entry.Value,
                        service.Decrypt(
                            storedValue,
                            $"client.{entry.Key}"));
                }
            }

            //Read using a fresh EF Core context.
            await using var readContext =
                new CargoHubDbContext(options, service);

            var retrieved = await readContext.Clients
                .AsNoTracking()
                .SingleAsync(x => x.Id == client.Id);

            //EF Core must return the original values.
            Assert.Equal(client.Name, retrieved.Name);
            Assert.Equal(client.Address, retrieved.Address);
            Assert.Equal(client.City, retrieved.City);
            Assert.Equal(client.ZipCode, retrieved.ZipCode);
            Assert.Equal(client.Province, retrieved.Province);
            Assert.Equal(client.Country, retrieved.Country);
            Assert.Equal(client.ContactName, retrieved.ContactName);
            Assert.Equal(client.ContactPhone, retrieved.ContactPhone);
            Assert.Equal(client.ContactEmail, retrieved.ContactEmail);
        }
        finally
        {
            //Remove only the fictional record created by this test.
            await using var connection =
                new NpgsqlConnection(connectionString);

            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(
                "DELETE FROM client WHERE id = @id",
                connection);

            command.Parameters.AddWithValue("id", client.Id);

            await command.ExecuteNonQueryAsync();
        }
    }

    [PiiDatabaseFact]
    public async Task Clients_AreSortedByDecryptedName()
    {
        string connectionString = GetConnectionString();
        var service = CreateService();

        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        string suffix = Guid.NewGuid().ToString("N");

        var clients = new List<Client>
        {
            new()
            {
                Name = $"Charlie-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Name = $"Alpha-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Name = $"Bravo-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            }
        };

        try
        {
            await using var context =
                new CargoHubDbContext(options, service);

            await context.Database.EnsureCreatedAsync();

            context.Clients.AddRange(clients);
            await context.SaveChangesAsync();

            var controller = new ClientsController(context);

            var response = await controller.GetClients(
                sortBy: "name");

            var okResult = Assert.IsType<OkObjectResult>(response);
            var result = Assert.IsAssignableFrom<IEnumerable<Client>>(
                okResult.Value);

            Assert.Equal(
                new[]
                {
                    $"Alpha-{suffix}",
                    $"Bravo-{suffix}",
                    $"Charlie-{suffix}"
                },
                result.Select(x => x.Name));
        }
        finally
        {
            await using var cleanupContext =
                new CargoHubDbContext(options, service);

            var ids = clients
                .Where(x => x.Id != 0)
                .Select(x => x.Id)
                .ToList();

            var records = await cleanupContext.Clients
                .Where(x => ids.Contains(x.Id))
                .ToListAsync();

            cleanupContext.Clients.RemoveRange(records);
            await cleanupContext.SaveChangesAsync();
        }
    }

    [PiiDatabaseFact]
    public async Task Suppliers_AreSortedByDecryptedName()
    {
        string connectionString = GetConnectionString();
        var service = CreateService();

        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        string suffix = Guid.NewGuid().ToString("N");

        var suppliers = new List<Supplier>
        {
            new()
            {
                Code = $"C-{suffix}",
                Name = $"Charlie-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Code = $"A-{suffix}",
                Name = $"Alpha-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Code = $"B-{suffix}",
                Name = $"Bravo-{suffix}",
                City = "Rotterdam",
                Country = "Nederland",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            }
        };

        try
        {
            await using var context =
                new CargoHubDbContext(options, service);

            await context.Database.EnsureCreatedAsync();

            context.Suppliers.AddRange(suppliers);
            await context.SaveChangesAsync();

            var controller = new SuppliersController(context);

            var response = await controller.GetSuppliers(
                sortBy: "name");

            var okResult = Assert.IsType<OkObjectResult>(response);
            var result = Assert.IsAssignableFrom<IEnumerable<Supplier>>(
                okResult.Value);

            Assert.Equal(
                new[]
                {
                    $"Alpha-{suffix}",
                    $"Bravo-{suffix}",
                    $"Charlie-{suffix}"
                },
                result.Select(x => x.Name));
        }
        finally
        {
            await using var cleanupContext =
                new CargoHubDbContext(options, service);

            var ids = suppliers
                .Where(x => x.Id != 0)
                .Select(x => x.Id)
                .ToList();

            var records = await cleanupContext.Suppliers
                .Where(x => ids.Contains(x.Id))
                .ToListAsync();

            cleanupContext.Suppliers.RemoveRange(records);
            await cleanupContext.SaveChangesAsync();
        }
    }

    [PiiDatabaseFact]
    public async Task Accounts_AreSortedByDecryptedName()
    {
        string connectionString = GetConnectionString();
        var service = CreateService();
        var emailHashService = CreateEmailLookupHashService();

        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        string suffix = Guid.NewGuid().ToString("N");

        var accounts = new List<Account>
        {
            new()
            {
                Name = $"Charlie-{suffix}",
                Email = $"charlie-{suffix}@example.com",
                Role = "admin",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Name = $"Alpha-{suffix}",
                Email = $"alpha-{suffix}@example.com",
                Role = "admin",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new()
            {
                Name = $"Bravo-{suffix}",
                Email = $"bravo-{suffix}@example.com",
                Role = "admin",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            }
        };

        try
        {
            await using var context =
                new CargoHubDbContext(options, service, emailHashService);

            await context.Database.EnsureCreatedAsync();

            context.Accounts.AddRange(accounts);
            await context.SaveChangesAsync();

            var accountService = new AccountManagementService(context);
            var controller = new AccountsController(context, accountService);

            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity(
                        [
                            new System.Security.Claims.Claim(
                                System.Security.Claims.ClaimTypes.Role,
                                "root")
                        ],
                        "TestAuthentication"))
                }
            };

            var response = await controller.List(sortBy: "name");

            var okResult = Assert.IsType<OkObjectResult>(response.Result);
            var result = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
                okResult.Value);

            Assert.Equal(
                new[]
                {
                    $"Alpha-{suffix}",
                    $"Bravo-{suffix}",
                    $"Charlie-{suffix}"
                },
                result.Select(x => x.Name));
        }
        finally
        {
            await using var cleanupContext =
                new CargoHubDbContext(options, service, emailHashService);

            var ids = accounts
                .Where(x => x.Id != 0)
                .Select(x => x.Id)
                .ToList();

            var records = await cleanupContext.Accounts
                .Where(x => ids.Contains(x.Id))
                .ToListAsync();

            cleanupContext.Accounts.RemoveRange(records);
            await cleanupContext.SaveChangesAsync();
        }
    }

    [PiiDatabaseFact]
    public async Task ModelCache_UsesCorrectEncryptionService()
    {
        string connectionString = GetConnectionString();

        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        var firstService = CreateService();
        var secondService = CreateService();

        await using var plainContext =
            new CargoHubDbContext(options);

        await using var firstContext =
            new CargoHubDbContext(options, firstService);

        await using var secondContext =
            new CargoHubDbContext(options, secondService);

        var plainProperty = plainContext.Model
            .FindEntityType(typeof(Client))!
            .FindProperty(nameof(Client.ContactEmail))!;

        var firstProperty = firstContext.Model
            .FindEntityType(typeof(Client))!
            .FindProperty(nameof(Client.ContactEmail))!;

        var secondProperty = secondContext.Model
            .FindEntityType(typeof(Client))!
            .FindProperty(nameof(Client.ContactEmail))!;

        //Encryption disabled models must not have a converter.
        Assert.Null(plainProperty.GetValueConverter());

        var firstConverter = firstProperty.GetValueConverter();
        var secondConverter = secondProperty.GetValueConverter();

        Assert.NotNull(firstConverter);
        Assert.NotNull(secondConverter);

        const string original = "cache-test@example.com";

        string firstEncrypted =
            (string)firstConverter!.ConvertToProvider(original)!;

        string secondEncrypted =
            (string)secondConverter!.ConvertToProvider(original)!;

        Assert.Equal(
            original,
            firstService.Decrypt(
                firstEncrypted, "client.contact_email"));

        Assert.Equal(
            original,
            secondService.Decrypt(
                secondEncrypted, "client.contact_email"));

        // second service must not reuse the first service's key.
        Assert.Throws<CryptographicException>(() =>
            secondService.Decrypt(
                firstEncrypted, "client.contact_email"));
    }
}
