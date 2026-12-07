using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Services;

/// <summary>Coördineert accountwrites en sleuteluitgifte met hetzelfde PostgreSQL-rijslot.</summary>
public sealed class AccountManagementService(CargoHubDbContext db)
{
    /// <summary>Aanroepen binnen een transactie; voorkomt sleuteluitgifte tijdens soft delete.</summary>
    public Task<Account?> LockAsync(int id, CancellationToken ct) => db.Accounts
        .FromSqlInterpolated($"SELECT * FROM public.account WHERE id = {id} FOR UPDATE")
        .SingleOrDefaultAsync(ct);

    /// <summary>Behoudt account en sleutelrecords voor historie, maar trekt alle toegang in.</summary>
    public async Task DeactivateAsync(Account account, CancellationToken ct)
    {
        account.IsActive = false;
        var keys = await db.ApiKeys.Where(key => key.AccountId == account.Id && key.IsActive).ToListAsync(ct);
        foreach (var key in keys) key.IsActive = false;
    }
}
