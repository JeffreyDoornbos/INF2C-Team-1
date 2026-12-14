namespace CargoHub.Api.Domain;

public sealed class BlockageEmailSettings
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; } = false;
    public DateTimeOffset? EnabledAt { get; set; }
    public string? FloorManagerEmail { get; set; }
}