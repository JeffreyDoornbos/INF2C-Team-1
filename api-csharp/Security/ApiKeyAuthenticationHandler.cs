using System.Security.Claims;
using System.Text.Encodings.Web;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.Security;

/// <summary>Authenticeert API_KEY tegen PostgreSQL, inclusief actieve account- en sleutelstatus.</summary>
public sealed class ApiKeyAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "API_KEY";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Monitoring blijft bereikbaar, ook bij een ongeldige sleutel of onbereikbare database.
        if (Context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            return AuthenticateResult.NoResult();
        if (!Request.Headers.TryGetValue(HeaderName, out var values)) return AuthenticateResult.NoResult();
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) || values[0]!.Length > 256)
            return AuthenticateResult.Fail("Invalid API key.");
        var hash = ApiKeySecrets.Hash(values[0]!);
        // Resolve de database pas wanneer authenticatie nodig is; monitoring blijft onafhankelijk.
        var db = Context.RequestServices.GetRequiredService<CargoHubDbContext>();
        var key = await db.ApiKeys.AsNoTracking().Include(key => key.Account)
            .SingleOrDefaultAsync(key => key.KeyHash == hash && key.IsActive && key.Account.IsActive,
                Context.RequestAborted);
        if (key is null || !AccessRules.Roles.Contains(key.Account.Role))
            return AuthenticateResult.Fail("Invalid API key.");
        Context.Items[typeof(ApiKey)] = key;
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, key.AccountId.ToString()),
            new Claim(ClaimTypes.Role, key.Account.Role),
            new Claim("api_key_id", key.Id.ToString()),
            new Claim("app", key.App)
        ], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return WriteProblem(StatusCodes.Status401Unauthorized, "A valid API_KEY header is required.");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        WriteProblem(StatusCodes.Status403Forbidden, "The account role or API key scope does not allow this action.");

    private Task WriteProblem(int status, string title)
    {
        Response.StatusCode = status;
        return Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = title },
            options: (System.Text.Json.JsonSerializerOptions?)null,
            contentType: "application/problem+json", cancellationToken: Context.RequestAborted);
    }
}

public sealed class CargoHubAccessRequirement : IAuthorizationRequirement;

/// <summary>Alle controllers krijgen dezelfde standaardweigering en centrale rol- en scopecontrole.</summary>
public sealed class CargoHubAccessHandler : AuthorizationHandler<CargoHubAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, CargoHubAccessRequirement requirement)
    {
        if (context.Resource is HttpContext http && http.Items[typeof(ApiKey)] is ApiKey key)
        {
            var resource = http.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .ElementAtOrDefault(2)?.ToLowerInvariant() ?? string.Empty;
            if (AccessRules.RoleAllows(key.Account.Role, resource, http.Request.Method) &&
                AccessRules.KeyAllows(key.EndpointAccess.RootElement, resource, http.Request.Method))
                context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}
