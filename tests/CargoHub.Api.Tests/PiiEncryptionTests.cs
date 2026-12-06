using System.Security.Cryptography;
using CargoHub.Api.Configuration;
using CargoHub.Api.Services.Security;

namespace CargoHub.Api.Tests;

public class PiiEncryptionTests
{
    private static PiiEncryptionService CreateService()
    {
        string key = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        var options = new PiiEncryptionOptions
        {
            ActiveKeyId = "test-key",

            Keys = new Dictionary<string, string>
            {
                { "test-key", key }
            }
        };

        return new PiiEncryptionService(options);
    }

    [Fact]
    public void EncryptDecrypt_ReturnsOriginalValue()
    {
        var service = CreateService();

        string original = "test@example.com";
        string field = "client.contact_email";

        string? encrypted = service.Encrypt(original, field);
        string? decrypted = service.Decrypt(encrypted, field);

        Assert.NotNull(encrypted);
        Assert.NotEqual(original, encrypted);
        Assert.StartsWith("v1:test-key:", encrypted);
        Assert.Equal(original, decrypted);
    }

    [Fact]
    public void Encrypt_SameValue_ReturnsDifferentCiphertext()
    {
        var service = CreateService();

        string? first = service.Encrypt(
            "Emma Jansen", "client.contact_name");

        string? second = service.Encrypt(
            "Emma Jansen", "client.contact_name");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Decrypt_WrongField_ThrowsException()
    {
        var service = CreateService();

        string? encrypted = service.Encrypt(
            "test@example.com", "client.contact_email");

        Assert.Throws<CryptographicException>(() =>
            service.Decrypt(encrypted, "client.contact_name"));
    }

    [Fact]
    public void EncryptDecrypt_Null_ReturnsNull()
    {
        var service = CreateService();

        Assert.Null(
            service.Encrypt(null, "client.contact_name"));

        Assert.Null(
            service.Decrypt(null, "client.contact_name"));
    }

    [Fact]
    public void Decrypt_WrongKey_ThrowsException()
    {
        var firstService = CreateService();
        var secondService = CreateService();

        string? encrypted = firstService.Encrypt(
            "Emma Jansen", "client.contact_name");

        Assert.Throws<CryptographicException>(() =>
            secondService.Decrypt(
                encrypted, "client.contact_name"));
    }
}
