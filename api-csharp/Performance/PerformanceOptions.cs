namespace CargoHub.Api.Performance;

public sealed class PerformanceOptions
{
    public string[] AdditionalDirectories { get; set; } = [];
    public string Directory { get; set; } = "Logs/Performance";
    public string InstanceId { get; set; } = "api-local";
}
