using System.Text.Json;

namespace CargoHub.Api.Security;

/// <summary>Centrale rechtenmatrix: accountrol én de scope van de gebruikte sleutel moeten toegang geven.</summary>
public static class AccessRules
{
    public const string Root = "root", Admin = "admin", User = "user";
    public const string Policy = "CargoHubAccess";
    public static readonly string[] Roles = [Root, Admin, User];
    public static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"];
    public static readonly string[] BusinessResources = ["warehouses", "locations", "items", "inventories",
        "clients", "suppliers", "orders", "shipments", "transfers", "item_groups", "item_lines", "item_types", "blockages"];
    public static readonly string[] ManagementResources = ["accounts", "api_keys"];
    public const string BlockageEmailSettings = "blockage-email-settings";

    public static bool RoleAllows(string role, string resource, string method)
    {
        if (!Methods.Contains(method)) return false;
        if (resource is "access" or "metrics") return role == Root && method == "GET";
        if (resource == BlockageEmailSettings) return role == Root && method is "GET" or "PUT";
        if (ManagementResources.Contains(resource)) return role is Root or Admin;
        if (!BusinessResources.Contains(resource)) return false;
        return role is Root or Admin || role == User && method is "GET" or "HEAD";
    }

    /// <summary>PO-afspraak FR-3: de beheerscope wordt bepaald door het accounttype.</summary>
    public static string? ManagedAccountRole(string role) => role switch
    {
        Root => Admin,
        Admin => User,
        _ => null
    };

    public static bool CanManageAccount(string actorRole, string targetRole) =>
        ManagedAccountRole(actorRole) is { } managed && managed == targetRole;

    public static bool CanManageKeys(string actorRole, int actorId, string targetRole, int targetId) =>
        CanManageAccount(actorRole, targetRole) || actorRole == Root && targetRole == Root && actorId == targetId;

    public static bool KeyAllows(JsonElement access, string resource, string method)
    {
        if (access.ValueKind != JsonValueKind.Object) return false;
        if (!access.TryGetProperty(resource, out var permissions) && !access.TryGetProperty("*", out permissions))
            return false;
        if (permissions.ValueKind != JsonValueKind.Object) return false;
        if (!permissions.TryGetProperty(method, out var allowed) && !permissions.TryGetProperty("*", out allowed))
            return false;
        return allowed.ValueKind == JsonValueKind.True;
    }

    public static bool ValidScope(Dictionary<string, Dictionary<string, bool>>? scope) =>
        scope is { Count: > 0 } && scope.All(resource =>
            (resource.Key == "*" || resource.Key == "access" || resource.Key == "metrics" || resource.Key == BlockageEmailSettings || BusinessResources.Contains(resource.Key) || ManagementResources.Contains(resource.Key)) &&
            resource.Value is { Count: > 0 } && resource.Value.Keys.All(method => method == "*" || Methods.Contains(method)));
}
