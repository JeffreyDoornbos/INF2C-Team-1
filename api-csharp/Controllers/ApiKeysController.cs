using System.Text.Json;
using System.Security.Claims;
using CargoHub.Api.Services;
using CargoHub.Api.Contracts;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

/// <summary>Sleutelbeheer volgt de FR-3-beheerscope. Root kan daarnaast eigen sleutels roteren.</summary>
[ApiController]
[Route("api/v1/api_keys")]
public sealed class ApiKeysController(CargoHubDbContext db, AccountManagementService accounts) : ControllerBase
{
    private bool MayManage(Account account) => AccessRules.CanManageKeys(
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0,
        account.Role, account.Id);

    /// <summary>Geeft alleen sleutelmetadata terug; nooit de originele sleutel of hash.</summary>
    [HttpGet("{accountId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(int accountId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, ct);
        if (account is null) return NotFound();
        if (!MayManage(account)) return Forbid();
        var keys = await db.ApiKeys.AsNoTracking().Where(x => x.AccountId == accountId).OrderBy(x => x.Id).ToListAsync(ct);
        return Ok(keys.Select(x => new { x.Id, x.AccountId, x.App, x.EndpointAccess, x.IsActive, x.CreatedAt }));
    }

    /// <summary>Geeft een sleutel eenmalig uit. Een user met een actieve sleutel krijgt 409; gebruik dan replace.</summary>
    [HttpPost("{accountId:int}")]
    [ProducesResponseType<CreatedApiKeyResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(int accountId, CreateApiKeyRequest request, CancellationToken ct)
    {
        return await Issue(accountId, request, replace: false, ct);
    }

    /// <summary>Vervangt alle actieve sleutels atomair door één nieuwe; de oude sleutels werken direct niet meer.</summary>
    [HttpPut("{accountId:int}/replace")]
    [ProducesResponseType<CreatedApiKeyResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Replace(int accountId, CreateApiKeyRequest request, CancellationToken ct) =>
        Issue(accountId, request, replace: true, ct);

    private async Task<IActionResult> Issue(int accountId, CreateApiKeyRequest request, bool replace, CancellationToken ct)
    {
        if (!AccessRules.ValidScope(request.EndpointAccess))
            return Problem(statusCode: 400, title: "endpoint_access must contain known resources and HTTP methods, or '*'.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await accounts.LockAsync(accountId, ct);
        if (account is null) return NotFound();
        if (!MayManage(account)) return Forbid();
        if (!account.IsActive) return Problem(statusCode: 409, title: "The account is inactive.");
        var activeKeys = await db.ApiKeys.Where(x => x.AccountId == accountId && x.IsActive).ToListAsync(ct);
        if (replace)
        {
            // Own root rotation uses POST followed by revoke with the new key; replacement would revoke the caller.
            if (activeKeys.Any(x => User.FindFirst("api_key_id")?.Value == x.Id.ToString()))
                return Problem(statusCode: 409, title: "Create an additional key with POST, then use it to revoke the old key.");
            foreach (var active in activeKeys) active.IsActive = false;
            // Persist revocations before insertion; both writes stay inside the same transaction.
            await db.SaveChangesAsync(ct);
        }
        else if (account.Role == AccessRules.User && activeKeys.Count > 0)
            return Problem(statusCode: 409, title: "The user already has an active key. Use PUT api_keys/{accountId}/replace.");
        var secret = ApiKeySecrets.Generate();
        var key = new ApiKey
        {
            AccountId = accountId, App = request.App.Trim(), KeyHash = ApiKeySecrets.Hash(secret),
            EndpointAccess = JsonSerializer.SerializeToDocument(request.EndpointAccess)
        };
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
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
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var key = await db.ApiKeys.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (key is null) return NotFound();
        var account = await accounts.LockAsync(key.AccountId, ct);
        if (account is null || !MayManage(account)) return Forbid();
        // De sleutel waarmee dit request is geautoriseerd blijft beschikbaar om lock-out te voorkomen.
        if (User.FindFirst("api_key_id")?.Value == key.Id.ToString())
            return Problem(statusCode: 409, title: "Use a different root key to revoke your current key.");
        key.IsActive = false;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}
