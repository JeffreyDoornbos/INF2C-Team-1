using System.Globalization;

namespace CargoHub.Api.Performance;

// Internal, server-owned feature; never populated from a request header.
internal sealed class RequestTiming(TimeProvider clock)
{
    public string RequestId { get; } = Guid.NewGuid().ToString("N");
    public string StartedAtUtc { get; } = clock.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    private readonly long _started = clock.GetTimestamp();
    private readonly object _gate = new();
    private EndMeasurement? _end;
    public string? Endpoint { get; set; }
    public bool FailedAfterHeaders { get; set; }
    public bool Aborted { get; set; }

    public static RequestTiming GetOrCreate(HttpContext context, TimeProvider clock)
    {
        var timing = context.Features.Get<RequestTiming>();
        if (timing is null) context.Features.Set(timing = new RequestTiming(clock));
        return timing;
    }

    public EndMeasurement Finish(HttpContext context)
    {
        lock (_gate)
        {
            if (_end is not null) return _end;
            var endCounter = clock.GetTimestamp();
            var ticks = endCounter - _started;
            var timestamp = clock.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            var aborted = Aborted || FailedAfterHeaders || context.RequestAborted.IsCancellationRequested;
            int? status = aborted && !context.Response.HasStarted ? null : context.Response.StatusCode;
            var outcome = aborted ? "request_aborted" : status switch
            {
                401 => "authentication_failed", 403 => "authorization_denied",
                >= 500 => "request_failed", _ => "request_completed"
            };
            return _end = new(timestamp, ticks, clock.TimestampFrequency, status, outcome, endCounter);
        }
    }
}

internal sealed record EndMeasurement(string Timestamp, long Ticks, long Frequency, int? StatusCode, string Outcome, long EndCounter)
{
    public decimal DurationSince(long start) => (decimal)(EndCounter - start) * 1000 / Frequency;
    public decimal DurationMs => (decimal)Ticks * 1000 / Frequency;
}
