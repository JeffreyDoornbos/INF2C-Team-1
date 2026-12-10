namespace CargoHub.Api.Domain;

public sealed class Warehouse
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string ZipCode { get; set; } = string.Empty;
    public string Province { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string ContactPhone { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int BlockageCheckIntervalMinutes { get; set; } = 15;
    public int OrderBlockageThresholdMinutes { get; set; } = 15;
    public int ShipmentBlockageThresholdMinutes { get; set; } = 15;
    public int TransferBlockageThresholdMinutes { get; set; } = 15;
}