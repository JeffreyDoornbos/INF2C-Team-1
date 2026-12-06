using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace CargoHub.Api.AccessLogging;

public sealed partial class AccessLogMiddleware(RequestDelegate next, TimeProvider clock,
    DailyAccessLogWriter writer, IConfiguration configuration)
{
    private static readonly object RecordedRequest = new();

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        var swagger = "/" + (configuration["Swagger:RoutePrefix"] ?? "swagger").Trim('/');
        if (!ApiPath().IsMatch(path) || context.Request.Path.StartsWithSegments(swagger,
                StringComparison.OrdinalIgnoreCase) || context.Items.ContainsKey(RecordedRequest))
        {
            await next(context);
            return;
        }

        context.Items[RecordedRequest] = true;
        var started = clock.GetTimestamp();
        // Read only server-owned metadata. Never use Request.Path as a fallback endpoint.
        var template = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        template = template is null ? null : "/" + template.TrimStart('~', '/');
        if (template is not null && !EndpointTemplate().IsMatch(template)) template = null;
        var requestId = context.TraceIdentifier;
        if (!RequestIdPattern().IsMatch(requestId)) requestId = Guid.NewGuid().ToString("N");
        var method = context.Request.Method;
        if (method is not ("GET" or "POST" or "PUT" or "DELETE" or "PATCH" or "HEAD" or "OPTIONS" or "CONNECT" or "TRACE"))
            method = "OTHER";
        var failedAfterHeaders = false;
        var aborted = false;
        var recorded = 0;

        // Kestrel calls this after its final status/response handling, also on failed requests.
        context.Response.OnCompleted(async () =>
        {
            if (Interlocked.Exchange(ref recorded, 1) != 0) return;
            var wasAborted = aborted || failedAfterHeaders || context.RequestAborted.IsCancellationRequested;
            int? status = wasAborted && !context.Response.HasStarted ? null : context.Response.StatusCode;
            var eventName = wasAborted ? "request_aborted" : status switch
            {
                401 => "authentication_failed",
                403 => "authorization_denied",
                >= 500 => "request_failed",
                _ => "request_completed"
            };
            var (accountId, roles) = Identity(context.User, status == 401);
            var record = new AccessLogRecord(
                clock.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                requestId, method, template, accountId, roles, status, eventName,
                Math.Round(clock.GetElapsedTime(started).TotalMilliseconds, 3));
            await writer.WriteAsync(record);
        });
        try
        {
            await next(context);
        }
        catch
        {
            // Preserve the API's error handling; do not swallow or log exception content here.
            aborted = context.RequestAborted.IsCancellationRequested;
            failedAfterHeaders = context.Response.HasStarted;
            throw;
        }
    }

    private static (object AccountId, string[] Roles) Identity(ClaimsPrincipal user, bool unauthorized)
    {
        var identity = user.Identities.FirstOrDefault(i => i.IsAuthenticated);
        var id = identity?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (unauthorized || id is null || !AccountIdPattern().IsMatch(id)) return (-1, ["undefined"]);
        var roles = identity!.FindAll(identity.RoleClaimType).Select(c => c.Value)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (roles.Length is 0 or > 16 || roles.Any(r => r == "undefined" || !RolePattern().IsMatch(r)))
            roles = ["undefined"];
        return (id, roles);
    }

    [GeneratedRegex(@"^/api/v[1-9][0-9]*(?:/|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiPath();
    [GeneratedRegex(@"^/api/v[1-9][0-9]*(?:/[A-Za-z0-9_{}:.-]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex EndpointTemplate();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RequestIdPattern();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AccountIdPattern();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.:-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RolePattern();
}
