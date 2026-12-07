namespace CargoHub.Api.Services.Security;

public interface IPiiEncryptionService
{
    string? Encrypt(string? plaintext, string field);

    string? Decrypt(string? ciphertext, string field);
}
