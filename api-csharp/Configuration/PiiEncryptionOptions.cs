namespace CargoHub.Api.Configuration;

public sealed class PiiEncryptionOptions
{
    public const string SectionName = "Encryption";

    public string ActiveKeyId { get; set; } = string.Empty;

    public Dictionary<string, string> Keys { get; set; } = new();
}
