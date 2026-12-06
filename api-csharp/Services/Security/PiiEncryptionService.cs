using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CargoHub.Api.Configuration;

namespace CargoHub.Api.Services.Security;

public sealed class PiiEncryptionService : IPiiEncryptionService
{
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string Version = "v1";

    private readonly string _activeKeyId;
    private readonly Dictionary<string, byte[]> _keys = new();

    public PiiEncryptionService(PiiEncryptionOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ActiveKeyId))
        {
            throw new InvalidOperationException(
                "Active encryption key ID is missing.");
        }

        foreach (var entry in options.Keys)
        {
            if (!Regex.IsMatch(entry.Key, @"\A[A-Za-z0-9_-]{1,64}\z"))
            {
                throw new InvalidOperationException(
                    "Invalid encryption key ID.");
            }

            byte[] key;

            try
            {
                key = Convert.FromBase64String(entry.Value);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException(
                    "Invalid encryption key format.");
            }

            if (key.Length != KeySize)
            {
                throw new InvalidOperationException(
                    "Encryption keys must contain 32 bytes.");
            }

            _keys.Add(entry.Key, key);
        }

        if (!_keys.ContainsKey(options.ActiveKeyId))
        {
            throw new InvalidOperationException(
                "Active encryption key was not found.");
        }

        _activeKeyId = options.ActiveKeyId;
    }

    public string? Encrypt(string? plaintext, string field)
    {
        if (plaintext is null)
        {
            return null;
        }

        ValidateField(field);

        byte[] key = _keys[_activeKeyId];

        //new random nonce for every encryption.
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);

        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] ciphertext = new byte[plaintextBytes.Length];
        byte[] tag = new byte[TagSize];

        byte[] aad = CreateAad(Version, _activeKeyId, field);

        try
        {
            //Encrypt& generate authentication tag
            using var aes = new AesGcm(key, TagSize);

            aes.Encrypt(
                nonce,
                plaintextBytes,
                ciphertext,
                tag,
                aad);

            //Combine nonce tag and ciphertext.
            byte[] payload = new byte[
                NonceSize + TagSize + ciphertext.Length];

            Buffer.BlockCopy(
                nonce, 0, payload, 0, NonceSize);

            Buffer.BlockCopy(
                tag, 0, payload, NonceSize, TagSize);

            Buffer.BlockCopy(
                ciphertext, 0, payload,
                NonceSize + TagSize, ciphertext.Length);

            return $"{Version}:{_activeKeyId}:" +
                   Convert.ToBase64String(payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public string? Decrypt(string? ciphertext, string field)
    {
        if (ciphertext is null)
        {
            return null;
        }

        ValidateField(field);

        string[] parts = ciphertext.Split(':', 3);

        if (parts.Length != 3 || parts[0] != Version)
        {
            throw new CryptographicException(
                "Unsupported encrypted data format.");
        }

        string keyId = parts[1];

        if (!_keys.TryGetValue(keyId, out byte[]? key))
        {
            throw new CryptographicException(
                "Encryption key was not found.");
        }

        byte[] payload;

        try
        {
            payload = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException)
        {
            throw new CryptographicException(
                "Invalid encrypted data.");
        }

        if (payload.Length < NonceSize + TagSize)
        {
            throw new CryptographicException(
                "Invalid encrypted data length.");
        }

        // Separate stored nonce, tag , ciphertext
        ReadOnlySpan<byte> nonce =
            payload.AsSpan(0, NonceSize);

        ReadOnlySpan<byte> tag =
            payload.AsSpan(NonceSize, TagSize);

        ReadOnlySpan<byte> encryptedBytes =
            payload.AsSpan(NonceSize + TagSize);

        byte[] plaintext = new byte[encryptedBytes.Length];

        byte[] aad = CreateAad(Version, keyId, field);

        try
        {
            using var aes = new AesGcm(key, TagSize);

            aes.Decrypt(
                nonce,
                encryptedBytes,
                tag,
                plaintext,
                aad);

            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException)
        {
            throw new CryptographicException(
                "Encrypted data could not be authenticated.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] CreateAad(
        string version,
        string keyId,
        string field)
    {
        return Encoding.UTF8.GetBytes(
            $"{version}:{keyId}:{field}");
    }

    private static void ValidateField(string field)
    {
        if (string.IsNullOrWhiteSpace(field) ||
            field.Contains(':'))
        {
            throw new ArgumentException(
                "Invalid encryption field identifier.");
        }
    }
}
