using System.Security.Cryptography;
using System.Text;

namespace CargoHub.Api.Security;

/// <summary>Genereert 256-bit willekeurige API-sleutels en maakt een niet-omkeerbare SHA-256-hash.</summary>
public static class ApiKeySecrets
{
    public static string Generate() => "ch_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
