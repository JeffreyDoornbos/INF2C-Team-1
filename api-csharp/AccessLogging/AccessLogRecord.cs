using System.Text.Json.Serialization;

namespace CargoHub.Api.AccessLogging;

// Deliberate allowlist: never serialize HttpContext, headers, bodies or exceptions.
public sealed record AccessLogRecord(
    [property: JsonPropertyName("timestamp")] string Timestamp,
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("http_method")] string HttpMethod,
    [property: JsonPropertyName("endpoint")] string? Endpoint,
    [property: JsonPropertyName("account_id")] object AccountId,
    [property: JsonPropertyName("roles")] string[] Roles,
    [property: JsonPropertyName("status_code")] int? StatusCode,
    [property: JsonPropertyName("event")] string Event,
    [property: JsonPropertyName("duration_ms")] double DurationMs)
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion => "1.0";
}
