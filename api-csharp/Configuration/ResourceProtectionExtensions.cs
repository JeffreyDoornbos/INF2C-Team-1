using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CargoHub.Api.Configuration;

public static class ResourceProtectionExtensions
{
    public static IServiceCollection AddResourceProtection(
        this IServiceCollection services, IConfiguration configuration)
    {
        // Read one centrally managed configuration at startup.
        var permitLimit = configuration.GetValue("RateLimiting:PermitLimit", 100);
        var windowSeconds = configuration.GetValue("RateLimiting:WindowSeconds", 60);
        var ingressLimit = configuration.GetValue("RateLimiting:IngressPermitLimit", 3000);
        var ingressWindow = configuration.GetValue("RateLimiting:IngressWindowSeconds", 60);

        if (permitLimit <= 0 || windowSeconds <= 0 || ingressLimit <= 0 || ingressWindow <= 0)
            throw new InvalidOperationException("RateLimiting values must be positive.");

        // Shared admission budget before database-backed authentication.
        services.AddSingleton<FixedWindowRateLimiter>(_ =>
            new FixedWindowRateLimiter(CreateOptions(ingressLimit, ingressWindow)));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var keyId = context.User.FindFirst("api_key_id")?.Value;
                if (!IsProtectedEndpoint(context) ||
                    context.User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(keyId))
                    return RateLimitPartition.GetNoLimiter("exempt");

                // Use  authenticated identifier, never the raw API_KEY header.
                return RateLimitPartition.GetFixedWindowLimiter("key:" + keyId,
                    _ => CreateOptions(permitLimit, windowSeconds));
            });
            options.OnRejected = (context, cancellationToken) =>
                WriteRejectionAsync(context.HttpContext, context.Lease, cancellationToken);
        });

        return services;
    }

    public static IApplicationBuilder UseResourceProtectionIngress(this IApplicationBuilder app)
    {
        var limiter = app.ApplicationServices.GetRequiredService<FixedWindowRateLimiter>();
        return app.Use(async (context, next) =>
        {
            if (IsProtectedEndpoint(context))
            {
                using var lease = limiter.AttemptAcquire(1);
                if (!lease.IsAcquired)
                {
                    await WriteRejectionAsync(context, lease, context.RequestAborted);
                    return;
                }
            }

            await next(context);
        });
    }

    private static bool IsProtectedEndpoint(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        return metadata?.GetMetadata<IAuthorizeData>() is not null &&
               metadata.GetMetadata<IAllowAnonymous>() is null;
    }

    private static FixedWindowRateLimiterOptions CreateOptions(int limit, int seconds) => new()
    {
        PermitLimit = limit,
        Window = TimeSpan.FromSeconds(seconds),
        QueueLimit = 0,
        AutoReplenishment = true
    };

    private static async ValueTask WriteRejectionAsync(
        HttpContext context, RateLimitLease lease, CancellationToken cancellationToken)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.CacheControl = "no-store";
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);

        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests. Try again later."
        }, options: (System.Text.Json.JsonSerializerOptions?)null,
            contentType: "application/problem+json", cancellationToken: cancellationToken);
    }
}
