using System.Text.Json;
using System.Text.Json.Serialization;

namespace CargoHub.Api.Domain;

/// <summary>Bevat uitsluitend de hash van de sleutel; de originele sleutel wordt nooit opgeslagen.</summary>
public sealed class ApiKey
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    [JsonIgnore] public Account Account { get; set; } = null!;
    [JsonIgnore] public string KeyHash { get; set; } = string.Empty;
    public string App { get; set; } = string.Empty;
    public JsonDocument EndpointAccess { get; set; } = JsonDocument.Parse("{}");
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
