using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.Performance;

public sealed partial class PerformanceMiddleware(RequestDelegate next, TimeProvider clock,
    DailyPerformanceLogWriter writer, IOptions<PerformanceOptions> options, IConfiguration configuration, ISlowRequestNotifier notifier)
{
    private static readonly object Recorded = new();
    public async Task InvokeAsync(HttpContext context)
    {
        var swagger = "/" + (configuration["Swagger:RoutePrefix"] ?? "swagger").Trim('/');
        var path = context.Request.Path.Value ?? "";
        if ((!ApiPath().IsMatch(path) && !string.Equals(path, "/health/ready", StringComparison.OrdinalIgnoreCase))
            || context.Request.Path.StartsWithSegments(swagger, StringComparison.OrdinalIgnoreCase)
            || context.Items.ContainsKey(Recorded))
        { await next(context); return; }
        context.Items[Recorded] = true;
        var timing = RequestTiming.GetOrCreate(context, clock);
        var method = context.Request.Method;
        if (method is not ("GET" or "POST" or "PUT" or "DELETE" or "PATCH" or "HEAD" or "OPTIONS" or "CONNECT" or "TRACE")) method = "OTHER";
        string? route = null;
        var done = 0;
        context.Response.OnCompleted(async () =>
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            var end = timing.Finish(context);
            var record = new PerformanceRecord(options.Value.InstanceId, timing.RequestId, timing.StartedAtUtc,
                end.Timestamp, method, timing.Endpoint ?? route, end.StatusCode, end.Outcome, end.Ticks, end.Frequency,
                end.DurationMs, PerformanceClassifier.IsSlow(end.Ticks, end.Frequency));
            await writer.WriteAsync(record);
            if (record.IsSlow) await notifier.NotifyAsync(record);
        });
        // Registered before routing; observe the selected original endpoint before error re-execution clears it.
        context.Response.OnStarting(() => { route ??= Template(context); return Task.CompletedTask; });
        try { await next(context); }
        catch
        {
            timing.Aborted |= context.RequestAborted.IsCancellationRequested;
            timing.FailedAfterHeaders |= context.Response.HasStarted;
            throw;
        }
        finally { route ??= Template(context); }
    }

    private static string? Template(HttpContext context)
    {
        var raw = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var template = raw is null ? null : "/" + raw.TrimStart('~', '/');
        return template is not null && template.Length <= 256 && SafeTemplate().IsMatch(template) ? template : null;
    }
    [GeneratedRegex(@"^/api/v[1-9][0-9]*(?:/|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex ApiPath();
    [GeneratedRegex(@"^(?:/api/v[1-9][0-9]*(?:/[A-Za-z0-9_{}:.-]+)*|/health/ready)\z")] private static partial Regex SafeTemplate();
}
