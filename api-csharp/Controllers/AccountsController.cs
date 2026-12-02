using CargoHub.Api.Contracts;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CargoHub.Api.Controllers;

/// <summary>Accountbeheer voor root; authenticatie en scopecontrole worden centraal afgedwongen.</summary>
[ApiController]
[Route("api/v1/accounts")]
public sealed class AccountsController(CargoHubDbContext db) : ControllerBase
{
    /// <summary>Toont accounts zonder API-sleutels of hashes.</summary>
    [HttpGet]
    [ProducesResponseType<IEnumerable<AccountResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<AccountResponse>>> List(CancellationToken ct) =>
        Ok(await db.Accounts.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new AccountResponse(x.Id, x.Name, x.Email, x.Role, x.IsActive, x.CreatedAt)).ToListAsync(ct));

    /// <summary>Maakt een account aan. E-mailadressen zijn hoofdletterongevoelig uniek.</summary>
    [HttpPost]
    [ProducesResponseType<AccountResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateAccountRequest request, CancellationToken ct)
    {
        var account = new Account { Name = request.Name.Trim(), Email = request.Email.Trim().ToLowerInvariant(), Role = request.Role };
        db.Accounts.Add(account);
        var error = await Save(ct);
        if (error is not null) return error;
        return StatusCode(StatusCodes.Status201Created, ResponseFor(account));
    }

    /// <summary>Wijzigt een account of deactiveert al zijn sleutels via is_active=false.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<AccountResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(int id, UpdateAccountRequest request, CancellationToken ct)
    {
        var account = await db.Accounts.FindAsync([id], ct);
        if (account is null) return NotFound();
        if (account.Role == AccessRules.Root)
            return Problem(statusCode: 409, title: "Root accounts cannot be changed through this endpoint.");
        if (request.Role == AccessRules.Root && !request.IsActive)
            return Problem(statusCode: 400, title: "A root account must remain active.");
        account.Name = request.Name.Trim();
        account.Email = request.Email.Trim().ToLowerInvariant();
        account.Role = request.Role;
        account.IsActive = request.IsActive;
        var error = await Save(ct);
        return error ?? Ok(ResponseFor(account));
    }

    private async Task<IActionResult?> Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return null; }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem(statusCode: 409, title: "An account with this email already exists."); }
    }

    private static AccountResponse ResponseFor(Account account) =>
        new(account.Id, account.Name, account.Email, account.Role, account.IsActive, account.CreatedAt);
}
