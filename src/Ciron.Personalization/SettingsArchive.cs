using System.Security.Cryptography;
using System.Text;

namespace Ciron.Personalization;

/// <summary>
/// Exports and imports the settings as a file encrypted with a password (RF-PER-08). The password
/// never leaves the device and is not stored: the key is derived from it with PBKDF2 (SHA-256) and
/// the content is sealed with AES-256-GCM. A wrong password, or an altered file, fails to open. The
/// file carries nothing that identifies the user; only the settings.
/// </summary>
public static class SettingsArchive
{
    // "CIRONST1": magic + version, so a future format can change without reading garbage.
    private static readonly byte[] Magic = "CIRONST1"u8.ToArray();
    private const int Iterations = 210_000; // OWASP PBKDF2-SHA256 guidance.
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;

    /// <summary>Seals <paramref name="json"/> with a key derived from <paramref name="password"/>.</summary>
    public static byte[] Encrypt(string json, string password)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var key = DeriveKey(password, salt);

        var plaintext = Encoding.UTF8.GetBytes(json);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagLength];
        using (var aes = new AesGcm(key, TagLength))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        CryptographicOperations.ZeroMemory(key);

        // Magic | salt | nonce | tag | ciphertext.
        var output = new byte[Magic.Length + SaltLength + NonceLength + TagLength + ciphertext.Length];
        var offset = 0;
        foreach (var part in new[] { Magic, salt, nonce, tag, ciphertext })
        {
            part.CopyTo(output, offset);
            offset += part.Length;
        }

        return output;
    }

    /// <summary>Opens a file made by <see cref="Encrypt"/>. Null when the password is wrong or the file is not ours or was altered.</summary>
    public static string? Decrypt(byte[] file, string password)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var header = Magic.Length + SaltLength + NonceLength + TagLength;
        if (file.Length < header || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            return null;
        }

        var salt = file.AsSpan(Magic.Length, SaltLength).ToArray();
        var nonce = file.AsSpan(Magic.Length + SaltLength, NonceLength);
        var tag = file.AsSpan(Magic.Length + SaltLength + NonceLength, TagLength);
        var ciphertext = file.AsSpan(header);

        var key = DeriveKey(password, salt);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null; // Wrong password or altered file.
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, KeyLength);
}
