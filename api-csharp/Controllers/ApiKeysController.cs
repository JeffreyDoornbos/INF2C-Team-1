using System.Text.Json;
using CargoHub.Api.Contracts;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

/// <summary>Root koppelt meerdere begrensde, intrekbare sleutels aan een account.</summary>
[ApiController]
[Route("api/v1/api_keys")]
public sealed class ApiKeysController(CargoHubDbContext db) : ControllerBase
{
    /// <summary>Geeft alleen sleutelmetadata terug; nooit de originele sleutel of hash.</summary>
    [HttpGet("{accountId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(int accountId, CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(x => x.Id == accountId, ct)) return NotFound();
        var keys = await db.ApiKeys.AsNoTracking().Where(x => x.AccountId == accountId).OrderBy(x => x.Id).ToListAsync(ct);
        return Ok(keys.Select(x => new { x.Id, x.AccountId, x.App, x.EndpointAccess, x.IsActive, x.CreatedAt }));
    }

    /// <summary>Genereert een sleutel die uitsluitend in deze response zichtbaar is. Bewaar hem veilig.</summary>
    [HttpPost("{accountId:int}")]
    [ProducesResponseType<CreatedApiKeyResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(int accountId, CreateApiKeyRequest request, CancellationToken ct)
    {
        if (!AccessRules.ValidScope(request.EndpointAccess))
            return Problem(statusCode: 400, title: "endpoint_access must contain known resources and HTTP methods, or '*'.");
        var account = await db.Accounts.FindAsync([accountId], ct);
        if (account is null) return NotFound();
        if (!account.IsActive) return Problem(statusCode: 409, title: "The account is inactive.");
        var secret = ApiKeySecrets.Generate();
        var key = new ApiKey
        {
            AccountId = accountId, App = request.App.Trim(), KeyHash = ApiKeySecrets.Hash(secret),
            EndpointAccess = JsonSerializer.SerializeToDocument(request.EndpointAccess)
        };
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, new CreatedApiKeyResponse(key.Id, accountId,
            key.App, secret, key.EndpointAccess.RootElement, key.CreatedAt));
    }

    /// <summary>Trekt een sleutel direct in. Het account en andere sleutels blijven bestaan.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Revoke(int id, CancellationToken ct)
    {
        var key = await db.ApiKeys.Include(x => x.Account).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (key is null) return NotFound();
        // De sleutel waarmee dit request is geautoriseerd blijft beschikbaar om lock-out te voorkomen.
        if (User.FindFirst("api_key_id")?.Value == key.Id.ToString())
            return Problem(statusCode: 409, title: "Use a different root key to revoke your current key.");
        key.IsActive = false;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
