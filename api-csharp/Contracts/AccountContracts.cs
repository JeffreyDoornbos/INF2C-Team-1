using System.ComponentModel.DataAnnotations;

namespace CargoHub.Api.Contracts;

public sealed record CreateAccountRequest(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, RegularExpression("^(root|admin|user)$")] string Role);

public sealed record UpdateAccountRequest(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, RegularExpression("^(root|admin|user)$")] string Role,
    bool IsActive);

public sealed record CreateApiKeyRequest(
    [Required, StringLength(120, MinimumLength = 1)] string App,
    [Required] Dictionary<string, Dictionary<string, bool>> EndpointAccess);

public sealed record AccountResponse(int Id, string Name, string Email, string Role, bool IsActive, DateTimeOffset CreatedAt);
public sealed record CreatedApiKeyResponse(int Id, int AccountId, string App, string ApiKey,
    System.Text.Json.JsonElement EndpointAccess, DateTimeOffset CreatedAt);
