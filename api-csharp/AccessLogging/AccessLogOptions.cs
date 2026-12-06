namespace CargoHub.Api.AccessLogging;

public sealed class AccessLogOptions
{
    public const string Section = "AccessLog";
    // Relative paths are resolved against the application's content root.
    public string Directory { get; set; } = "Logs/Access";
}
