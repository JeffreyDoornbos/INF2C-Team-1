
namespace CargoHub.Api.Domain;

public sealed class BlockageNotification
{
    public int Id { get; set; }

    public int WarehouseId { get; set; }

    public string ProcessType { get; set; } = string.Empty;

    public int ProcessId { get; set; }

    public DateTimeOffset StatusChangedAt { get; set; }

    public DateTimeOffset NotifiedAt { get; set; }
}
