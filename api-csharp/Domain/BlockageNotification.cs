namespace CargoHub.Api.Domain;

public sealed class BlockageNotification
{
    public int Id { get; set; }

    public int WarehouseId { get; set; }

    public string ProcessType { get; set; } = string.Empty;

    public int ProcessId { get; set; }

    public DateTimeOffset StatusChangedAt { get; set; }

    public DateTimeOffset NotifiedAt { get; set; }

    public DateTimeOffset? EmailSentAt { get; set; }

    public int EmailAttempts { get; set; }

    public string? LastEmailError { get; set; }

    // Tijdstip waarop een worker de verzending heeft geclaimd.
    public DateTimeOffset? EmailClaimedAt { get; set; }

    // Unieke identificatie van de actieve verzendclaim.
    public Guid? EmailClaimToken { get; set; }
}