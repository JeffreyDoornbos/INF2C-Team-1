using System.Security.Cryptography;
using System.Text;

namespace CargoHub.Api.Services.Security;

public sealed class EmailLookupHashService
{
    private readonly byte[] _key;

    public EmailLookupHashService(string base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new InvalidOperationException(
                "Email lookup key is missing.");
        }

        _key = Convert.FromBase64String(base64Key);

        if (_key.Length != 32)
        {
            throw new InvalidOperationException(
                "Email lookup key must contain 32 bytes.");
        }
    }

    // Normalize email addresses before hashing.
    public static string Normalize(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ArgumentException(
                "Email address cannot be empty.");
        }

        return email.Trim().ToLowerInvariant();
    }

    // Generate a deterministic keyed hash.
    public string ComputeHash(string email)
    {
        string normalizedEmail = Normalize(email);

        byte[] emailBytes =
            Encoding.UTF8.GetBytes(normalizedEmail);

        try
        {
            byte[] hash =
                HMACSHA256.HashData(_key, emailBytes);

            return Convert.ToHexString(hash)
                .ToLowerInvariant();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(emailBytes);
        }
    }
}