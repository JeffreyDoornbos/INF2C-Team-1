using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Security;

/// <summary>Maakt uitsluitend bij een lege accounttabel het eerste root-account aan, via een expliciet CLI-commando.</summary>
public static class RootBootstrap
{
    public static async Task<bool> InitializeAsync(CargoHubDbContext db, IConfiguration config, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Een transactieslot voorkomt dubbele initialisatie door gelijktijdige bootstrapcommando's.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7246001)", ct);
        if (await db.Accounts.AnyAsync(ct)) return false;
        var name = config["Bootstrap:Root:Name"]?.Trim();
        var email = config["Bootstrap:Root:Email"]?.Trim().ToLowerInvariant();
        var secret = config["Bootstrap:Root:ApiKey"];
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || email is null || email.Length > 254 ||
            !new EmailAddressAttribute().IsValid(email) || string.IsNullOrWhiteSpace(secret) || secret.Length is < 32 or > 256)
            throw new InvalidOperationException("Configure Bootstrap__Root__Name, Email and a randomly generated ApiKey (32-256 characters).");
        var account = new Account { Name = name, Email = email, Role = AccessRules.Root };
        account.ApiKeys.Add(new ApiKey
        {
            App = "root-bootstrap", KeyHash = ApiKeySecrets.Hash(secret),
            EndpointAccess = JsonDocument.Parse("""{"*":{"*":true}}""")
        });
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
