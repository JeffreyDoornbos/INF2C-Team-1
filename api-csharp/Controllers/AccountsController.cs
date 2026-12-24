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

    /// <summary>Toont accounts van het toegestane type met paginering, filtering en sortering.</summary>
    [HttpGet]
    [ProducesResponseType<IEnumerable<AccountResponse>>(200)]
    public async Task<ActionResult<IEnumerable<AccountResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id",
        CancellationToken ct = default)
    {
        var validationError = ListQueryOptions.Validate(page, size, from, to);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        var allowedSortFields = new[] { "id", "name", "email", "createdAt" };
        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, name, email, createdAt.");
        }

        var managedRole = AccessRules.ManagedAccountRole(Role);

        var query = db.Accounts
            .AsNoTracking()
            .Where(x => x.Role == managedRole);

        if (from.HasValue)
        {
            var fromDate = ListQueryOptions.StartOfUtcDay(from.Value);
            query = query.Where(x => x.CreatedAt >= fromDate);
        }

        if (to.HasValue)
        {
            var toDateExclusive = ListQueryOptions.StartOfNextUtcDay(to.Value);
            query = query.Where(x => x.CreatedAt < toDateExclusive);
        }

        var descending = ListQueryOptions.IsDescending(sort);
        var offset = ListQueryOptions.GetOffset(page, size);

        List<Account> accountsToReturn;

        if (sortBy.Equals("name", StringComparison.OrdinalIgnoreCase)
            || sortBy.Equals("email", StringComparison.OrdinalIgnoreCase))
        {
            // Haal de gefilterde accounts op zodat EF Core de versleutelde
            // velden eerst kan ontsleutelen voordat we erop sorteren.
            var filteredAccounts = await query.ToListAsync(ct);

            IEnumerable<Account> sortedAccounts = sortBy.ToLowerInvariant() switch
            {
                "name" => descending
                    ? filteredAccounts
                        .OrderByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(x => x.Id)
                    : filteredAccounts
                        .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(x => x.Id),

                "email" => descending
                    ? filteredAccounts
                        .OrderByDescending(x => x.Email, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(x => x.Id)
                    : filteredAccounts
                        .OrderBy(x => x.Email, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(x => x.Id),

                _ => filteredAccounts.OrderBy(x => x.Id)
            };

            accountsToReturn = sortedAccounts
                .Skip(offset)
                .Take(size)
                .ToList();
        }
        else
        {
            var sortedQuery = descending
                ? query.OrderByDescending(x => x.Id)
                : query.OrderBy(x => x.Id);

            if (sortBy.Equals("createdAt", StringComparison.OrdinalIgnoreCase))
            {
                sortedQuery = descending
                    ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                    : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id);
            }

            accountsToReturn = await sortedQuery
                .Skip(offset)
                .Take(size)
                .ToListAsync(ct);
        }

        var result = accountsToReturn
            .Select(x => new AccountResponse(
                x.Id, x.Name, x.Email, x.Role, x.IsActive, x.CreatedAt))
            .ToList();

        return Ok(result);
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
