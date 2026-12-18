using System.Text.Json;

namespace CargoHub.Api.AccessLogging;

/// <summary>Operational sink that never renders free text, exception details or scopes.</summary>
public sealed class PrivacyConsoleLoggerProvider(TextWriter output) : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly TextWriter _output = output;
    public ILogger CreateLogger(string categoryName) => new MetadataLogger(this);
    public void Dispose() { } // The host owns Console.Out.

    private sealed class MetadataLogger(PrivacyConsoleLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            // No formatter invocation: it may contain a request URL, credentials or PII.
            var line = JsonSerializer.Serialize(new
            {
                timestamp = DateTimeOffset.UtcNow.ToString("O"),
                level = logLevel.ToString(),
                event_id = eventId.Id,
                code = eventId.Id switch { 7401 => "access_log_write_failed", 2301 => "performance_log_write_failed", 2302 => "performance_cleanup_failed", 2303 => "performance_notification_failed", _ => "operational_event" }
            });
            lock (owner._gate) owner._output.WriteLine(line);
        }
    }
}
