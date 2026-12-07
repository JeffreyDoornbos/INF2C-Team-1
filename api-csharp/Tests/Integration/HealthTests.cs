using System.Net;
using System.Text.Json;
using CargoHub.Api.IntegrationTests.Infrastructure;

namespace CargoHub.Api.IntegrationTests.Integration;

/// <summary>Controleert de publieke monitoringroute zonder API-sleutel of bereikbare database.</summary>
public sealed class HealthTests
{
    /// <summary>Geeft voor de ingestelde API-versie altijd 200 OK zolang de API draait.</summary>
    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task Health_ReturnsOkWithoutAuthenticationOrDatabase(string version)
    {
        await using var factory = new ApiFactory(
            "Host=127.0.0.1;Port=1;Database=unavailable;Username=test;Password=test;Timeout=1",
            apiVersion: version, authenticated: false);
        using var client = factory.CreateClient();
        // Ook een ongeldige meegegeven sleutel mag de publieke livenesscheck niet naar de database sturen.
        client.DefaultRequestHeaders.Add("API_KEY", "invalid-monitoring-key");

        using var response = await client.GetAsync($"/api/{version}/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", result.RootElement.GetProperty("status").GetString());
        Assert.Equal(version, result.RootElement.GetProperty("version").GetString());
    }
}
