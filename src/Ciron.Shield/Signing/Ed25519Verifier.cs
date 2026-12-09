using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Ciron.Shield.Signing;

/// <summary>
/// Ed25519 signature verification for lists, extensions and updates (CLAUDE.md rule 8, RI-COM-03).
/// Only verifies: private keys never live in the app nor in the repository.
/// </summary>
public static class Ed25519Verifier
{
    public const int PublicKeyLength = 32;
    public const int SignatureLength = 64;

    /// <summary>True only when the signature is a valid Ed25519 signature of the data by that key.</summary>
    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeyLength || signature.Length != SignatureLength)
        {
            return false;
        }

        try
        {
            var signer = new Ed25519Signer();
            signer.Init(forSigning: false, new Ed25519PublicKeyParameters(publicKey.ToArray(), 0));
            var bytes = data.ToArray();
            signer.BlockUpdate(bytes, 0, bytes.Length);
            return signer.VerifySignature(signature.ToArray());
        }
        catch (ArgumentException)
        {
            return false; // Malformed key.
        }
    }

    /// <summary>Parses a base64 key or signature of the expected length; null when it is not one.</summary>
    public static byte[]? ParseBase64(string? text, int expectedLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(text.Trim());
            return bytes.Length == expectedLength ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
