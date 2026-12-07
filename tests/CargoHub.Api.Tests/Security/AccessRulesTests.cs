using System.Text.Json;
using CargoHub.Api.Security;

namespace CargoHub.Api.Tests.Security;

/// <summary>Test de volledige rollenmatrix en het begrenzen van rechten per API-sleutel.</summary>
public sealed class AccessRulesTests
{
    public static IEnumerable<object[]> RoleCases()
    {
        foreach (var role in AccessRules.Roles)
        foreach (var resource in AccessRules.BusinessResources.Concat(AccessRules.ManagementResources))
        foreach (var method in AccessRules.Methods)
        {
            var management = AccessRules.ManagementResources.Contains(resource);
            var expected = management ? role is "root" or "admin" : role != "user" || method is "GET" or "HEAD";
            yield return [role, resource, method, expected];
        }
    }

    /// <summary>Elke combinatie van rol, hoofdresource en HTTP-methode heeft een expliciete verwachting.</summary>
    [Theory]
    [MemberData(nameof(RoleCases))]
    public void RoleMatrix_GrantsOnlyDocumentedActions(string role, string resource, string method, bool expected) =>
        Assert.Equal(expected, AccessRules.RoleAllows(role, resource, method));

    /// <summary>Onbekende rollen, resources en methodes krijgen nooit stilzwijgend toegang.</summary>
    [Theory]
    [InlineData("superuser", "items", "GET")]
    [InlineData("root", "future_sensitive_resource", "GET")]
    [InlineData("root", "items", "TRACE")]
    public void UnknownPermissions_AreDenied(string role, string resource, string method) =>
        Assert.False(AccessRules.RoleAllows(role, resource, method));

    /// <summary>Een expliciete false of ontbrekende permission mag niet via een wildcard worden opgewaardeerd.</summary>
    [Theory]
    [InlineData("items", "GET", true)]
    [InlineData("items", "POST", false)]
    [InlineData("items", "DELETE", false)]
    [InlineData("warehouses", "GET", true)]
    public void KeyScope_RespectsExplicitResourceAndMethodRules(string resource, string method, bool expected)
    {
        using var scope = JsonDocument.Parse("""{"*":{"*":true},"items":{"GET":true,"POST":false}}""");
        Assert.Equal(expected, AccessRules.KeyAllows(scope.RootElement, resource, method));
    }

    /// <summary>Foutieve of lege scopegegevens geven geen toegang.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"items\":true}")]
    [InlineData("{\"items\":{\"GET\":\"true\"}}")]
    public void InvalidScope_IsDenied(string json)
    {
        using var scope = JsonDocument.Parse(json);
        Assert.False(AccessRules.KeyAllows(scope.RootElement, "items", "GET"));
    }

    /// <summary>Een gegenereerde sleutel is willekeurig en wordt niet leesbaar in de hash opgeslagen.</summary>
    [Fact]
    public void KeyGeneration_UsesIndependent256BitSecrets()
    {
        var first = ApiKeySecrets.Generate();
        var second = ApiKeySecrets.Generate();
        Assert.StartsWith("ch_", first);
        Assert.Equal(67, first.Length);
        Assert.NotEqual(first, second);
        Assert.Equal(64, ApiKeySecrets.Hash(first).Length);
        Assert.NotEqual(first, ApiKeySecrets.Hash(first));
        Assert.NotEqual(ApiKeySecrets.Hash(first), ApiKeySecrets.Hash(second));
    }
}
