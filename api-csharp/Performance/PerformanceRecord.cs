using System.Text.Json.Serialization;

namespace CargoHub.Api.Performance;

public sealed record PerformanceRecord(
    [property: JsonPropertyName("instance_id")] string InstanceId,
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("started_at_utc")] string StartedAtUtc,
    [property: JsonPropertyName("timestamp")] string Timestamp,
    [property: JsonPropertyName("http_method")] string HttpMethod,
    [property: JsonPropertyName("endpoint")] string? Endpoint,
    [property: JsonPropertyName("status_code")] int? StatusCode,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("elapsed_ticks")] long ElapsedTicks,
    [property: JsonPropertyName("timestamp_frequency")] long TimestampFrequency,
    [property: JsonPropertyName("duration_ms")] decimal DurationMs,
    [property: JsonPropertyName("is_slow")] bool IsSlow)
{
    [JsonPropertyName("schema_version")] public string SchemaVersion => "1.0";
    [JsonPropertyName("threshold_ms")] public int ThresholdMs => 300;
}
