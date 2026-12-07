using System.Security.Claims;
using CargoHub.Api.Contracts;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CargoHub.Api.Controllers;

/// <summary>FR-3: root beheert admins; admins beheren users. Records worden nooit fysiek verwijderd.</summary>
[ApiController]
[Route("api/v1/accounts")]
public sealed class AccountsController(CargoHubDbContext db, AccountManagementService accounts) : ControllerBase
{
    private string Role => User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

    /// <summary>Toont alleen accounts van het toegestane type, inclusief gedeactiveerde accounts voor beheer.</summary>
    [HttpGet]
    [ProducesResponseType<IEnumerable<AccountResponse>>(200)]
    public async Task<ActionResult<IEnumerable<AccountResponse>>> List(CancellationToken ct)
    {
        var managedRole = AccessRules.ManagedAccountRole(Role);
        return Ok(await db.Accounts.AsNoTracking().Where(x => x.Role == managedRole).OrderBy(x => x.Id)
            .Select(x => new AccountResponse(x.Id, x.Name, x.Email, x.Role, x.IsActive, x.CreatedAt)).ToListAsync(ct));
    }

    /// <summary>Haalt één account op binnen de beheerscope van de aanvrager.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<AccountResponse>(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (account is null) return NotFound();
        return AccessRules.CanManageAccount(Role, account.Role) ? Ok(ResponseFor(account)) : Forbid();
    }

    /// <summary>Root maakt admins; admins maken users. E-mailadressen zijn hoofdletterongevoelig uniek.</summary>
    [HttpPost]
    [ProducesResponseType<AccountResponse>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Create(CreateAccountRequest request, CancellationToken ct)
    {
        if (!AccessRules.CanManageAccount(Role, request.Role)) return Forbid();
        var account = new Account { Name = request.Name.Trim(), Email = request.Email.Trim().ToLowerInvariant(), Role = request.Role };
        db.Accounts.Add(account);
        var error = await Save(ct);
        return error ?? StatusCode(201, ResponseFor(account));
    }

    /// <summary>Wijzigt gegevens of actiefstatus. Rollen wisselen en root-accounts wijzigen is niet toegestaan.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<AccountResponse>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Update(int id, UpdateAccountRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await accounts.LockAsync(id, ct);
        if (account is null) return NotFound();
        if (!AccessRules.CanManageAccount(Role, account.Role) || request.Role != account.Role) return Forbid();
        account.Name = request.Name.Trim();
        account.Email = request.Email.Trim().ToLowerInvariant();
        if (!request.IsActive) await accounts.DeactivateAsync(account, ct);
        else account.IsActive = true; // Eerder ingetrokken sleutels blijven ingetrokken.
        var error = await Save(ct);
        if (error is not null) return error;
        await transaction.CommitAsync(ct);
        return Ok(ResponseFor(account));
    }

    /// <summary>Soft delete: deactiveert account en alle sleutels atomair; herhalen geeft opnieuw 204.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await accounts.LockAsync(id, ct);
        if (account is null) return NotFound();
        if (!AccessRules.CanManageAccount(Role, account.Role)) return Forbid();
        await accounts.DeactivateAsync(account, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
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
