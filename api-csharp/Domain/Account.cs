using System.Text.Json.Serialization;

namespace CargoHub.Api.Domain;

/// <summary>Een account bezit een rol en één of meer afzonderlijk intrekbare API-sleutels.</summary>
public sealed class Account
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    // NFR-5: Keyed hash used to enforce email uniqueness
    [JsonIgnore]
    public string? EmailLookupHash { get; set; }
    public string Role { get; set; } = "user";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    [JsonIgnore]
    public List<ApiKey> ApiKeys { get; set; } = [];
}
