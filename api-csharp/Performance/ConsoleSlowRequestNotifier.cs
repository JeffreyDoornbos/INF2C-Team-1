using System.Text.Json;

namespace CargoHub.Api.Performance;

public interface ISlowRequestNotifier { Task NotifyAsync(PerformanceRecord record); }

public sealed class ConsoleSlowRequestNotifier : ISlowRequestNotifier
{
    private readonly TextWriter _output;
    private readonly ILogger<ConsoleSlowRequestNotifier> _logger;
    private readonly object _gate = new();
    private long _failed;
    public long FailedNotifications => Interlocked.Read(ref _failed);
    public ConsoleSlowRequestNotifier(ILogger<ConsoleSlowRequestNotifier> logger) : this(Console.Out,logger) { }
    public ConsoleSlowRequestNotifier(TextWriter output,ILogger<ConsoleSlowRequestNotifier> logger) { _output=output;_logger=logger; }
    public Task NotifyAsync(PerformanceRecord record)
    {
        try
        {
            // Validate provenance-independent shape as an extra guard; only the internal DTO reaches this sink.
            var safe=PerformanceRecordCodec.Parse(JsonSerializer.Serialize(record));
            if (!safe.IsSlow) return Task.CompletedTask;
            var line=JsonSerializer.Serialize(new { timestamp=safe.Timestamp,code="slow_request",instance_id=safe.InstanceId,
                request_id=safe.RequestId,http_method=safe.HttpMethod,endpoint=safe.Endpoint,status_code=safe.StatusCode,
                outcome=safe.Outcome,duration_ms=safe.DurationMs,threshold_ms=safe.ThresholdMs });
            lock(_gate) _output.WriteLine(line);
        }
        catch(Exception ex) when(ex is IOException or ObjectDisposedException or UnauthorizedAccessException or PerformanceReadException)
        {
            Interlocked.Increment(ref _failed);
            _logger.LogCritical(new EventId(2303,"PerformanceNotificationFailed"),"Performance notification failed.");
        }
        return Task.CompletedTask;
    }
}
