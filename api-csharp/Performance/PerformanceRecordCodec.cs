using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CargoHub.Api.Performance;

public sealed class PerformanceReadException : Exception;

public static class PerformanceRecordCodec
{
    public static PerformanceRecord Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var e = doc.RootElement;
            string[] fields = ["schema_version","instance_id","request_id","started_at_utc","timestamp","http_method","endpoint","status_code","outcome","elapsed_ticks","timestamp_frequency","duration_ms","threshold_ms","is_slow"];
            if (e.ValueKind != JsonValueKind.Object) throw new PerformanceReadException();
            var names = e.EnumerateObject().Select(p => p.Name).ToArray();
            if (names.Length != fields.Length || names.Distinct().Count()!=fields.Length || fields.Except(names).Any()
                || e.GetProperty("schema_version").GetString()!="1.0" || e.GetProperty("threshold_ms").GetInt32()!=300) throw new PerformanceReadException();
            var r = JsonSerializer.Deserialize<PerformanceRecord>(line) ?? throw new PerformanceReadException();
            bool Fits(string? value,string pattern,int max) => value is not null && value.Length<=max && Regex.IsMatch(value,pattern);
            if (!Fits(r.InstanceId,@"^[A-Za-z0-9][A-Za-z0-9_-]*\z",64) || !Fits(r.RequestId,@"^[a-f0-9]{32}\z",32)
                || !new[]{"GET","POST","PUT","DELETE","PATCH","HEAD","OPTIONS","CONNECT","TRACE","OTHER"}.Contains(r.HttpMethod)
                || (r.Endpoint is not null && !Fits(r.Endpoint,@"^(?:/api/v[1-9][0-9]*(?:/[A-Za-z0-9_{}:.-]+)*|/health/ready)\z",256))
                || r.ElapsedTicks<0 || r.TimestampFrequency<=0 || r.DurationMs!=(decimal)r.ElapsedTicks*1000/r.TimestampFrequency
                || r.IsSlow!=PerformanceClassifier.IsSlow(r.ElapsedTicks,r.TimestampFrequency)) throw new PerformanceReadException();
            Instant(r.Timestamp); Instant(r.StartedAtUtc);
            if (r.StatusCode is not null && r.StatusCode is not (>=200 and <=599)) throw new PerformanceReadException();
            if (!(r.Outcome switch { "request_aborted"=>true,"authentication_failed"=>r.StatusCode==401,
                "authorization_denied"=>r.StatusCode==403,"request_failed"=>r.StatusCode>=500,
                "request_completed"=>r.StatusCode is >=200 and <=499 && r.StatusCode is not (401 or 403),_=>false })) throw new PerformanceReadException();
            return r;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new PerformanceReadException(); }
    }
    public static DateTimeOffset Instant(string value) => DateTimeOffset.ParseExact(value,"yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
}
