namespace CargoHub.Api.Auditing;

public sealed class AuditOptions
{
    // Other slots are mounted read-only. Never accept directories from a request.
    public string[] AdditionalDirectories { get; set; } = [];
}
