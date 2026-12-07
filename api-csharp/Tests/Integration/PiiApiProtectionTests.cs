using System.Net;
using System.Net.Http.Json;
using CargoHub.Api.IntegrationTests.Infrastructure;

namespace CargoHub.Api.IntegrationTests.Integration;

[Collection("PostgreSQL API")]
public sealed class PiiApiProtectionTests(PostgresFixture fixture)
{
    [Fact]
    public async Task PersonalDataResponse_DisablesCaching()
    {
        using var response =
            await fixture.Client.GetAsync("/api/v1/accounts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task UnauthorizedResponse_DisablesCaching()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            authenticated: false);

        using var client = factory.CreateClient();

        using var response =
            await client.GetAsync("/api/v1/accounts");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task DuplicateEmail_DoesNotExposeSensitiveDetails()
    {
        string email =
            $"gdpr-{Guid.NewGuid():N}@example.invalid";

        const string name = "GDPR privacy test";

        using var created = await fixture.Client.PostAsJsonAsync(
            "/api/v1/accounts",
            new
            {
                name,
                email,
                role = "admin"
            });

        Assert.Equal(
            HttpStatusCode.Created,
            created.StatusCode);

        using var duplicate = await fixture.Client.PostAsJsonAsync(
            "/api/v1/accounts",
            new
            {
                name,
                email,
                role = "admin"
            });

        Assert.Equal(
            HttpStatusCode.Conflict,
            duplicate.StatusCode);

        string body =
            await duplicate.Content.ReadAsStringAsync();

        Assert.DoesNotContain(email, body);
        Assert.DoesNotContain(name, body);
        Assert.DoesNotContain("email_lookup_hash", body);
        Assert.DoesNotContain("PostgresException", body);
        Assert.DoesNotContain("DbUpdateException", body);
        Assert.DoesNotContain("23505", body);

        Assert.True(duplicate.Headers.CacheControl?.NoStore);
    }
}