using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Services.Security;
using Xunit;

namespace CargoHub.Api.Tests;

public sealed class PiiKeyRotationTests
{
    [Fact]
    public void KeyRotation_OldAndNewCiphertextRemainReadable()
    {
        string oldKey = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        string newKey = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        const string plaintext = "GDPR rotation test";
        const string field = "client.name";

        // Encrypt data using the original key.
        var originalService = new PiiEncryptionService(
            new PiiEncryptionOptions
            {
                ActiveKeyId = "key01",
                Keys = new Dictionary<string, string>
                {
                    ["key01"] = oldKey
                }
            });

        string oldCiphertext =
            originalService.Encrypt(plaintext, field)!;

        // Activate the new key while retaining the original key.
        var rotatedService = new PiiEncryptionService(
            new PiiEncryptionOptions
            {
                ActiveKeyId = "key02",
                Keys = new Dictionary<string, string>
                {
                    ["key01"] = oldKey,
                    ["key02"] = newKey
                }
            });

        string newCiphertext =
            rotatedService.Encrypt(plaintext, field)!;

        // Verify that new data uses the new active key.
        Assert.StartsWith("v1:key01:", oldCiphertext);
        Assert.StartsWith("v1:key02:", newCiphertext);

        // Verify that both old and new data remain readable.
        Assert.Equal(plaintext,
            rotatedService.Decrypt(oldCiphertext, field));

        Assert.Equal(plaintext,
            rotatedService.Decrypt(newCiphertext, field));

        Assert.NotEqual(oldCiphertext, newCiphertext);
    }
}