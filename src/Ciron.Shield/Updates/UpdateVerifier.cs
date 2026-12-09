using Ciron.Shield.Signing;

namespace Ciron.Shield.Updates;

/// <summary>Where Ciron's own updates are published and the key that must have signed them.</summary>
/// <param name="ManifestUri">https address of the update manifest; null when updates are not configured.</param>
/// <param name="PublicKey">Ed25519 public key (32 bytes) of Arcasoft.</param>
public sealed record UpdateOptions(Uri? ManifestUri, byte[]? PublicKey)
{
    public static UpdateOptions NotConfigured { get; } = new(null, null);

    public bool IsConfigured
        => ManifestUri is { IsAbsoluteUri: true } && ManifestUri.Scheme == Uri.UriSchemeHttps
           && PublicKey is { Length: Ed25519Verifier.PublicKeyLength };
}

public enum UpdateVerdict
{
    /// <summary>The installer is signed by Arcasoft's key: it may be installed.</summary>
    Valid,

    /// <summary>The signature does not match: the installer was altered or signed by someone else. It is rejected.</summary>
    Invalid,

    /// <summary>No key is configured, so no update can be trusted. Nothing is installed.</summary>
    NotConfigured,
}

/// <summary>
/// Checks that an update installer was signed by Arcasoft before it can be installed (RF-ACT-01,
/// CLAUDE.md rule 8, RI-COM-03). It only verifies: the private key never lives in the app nor in
/// the repository, so until the public key is configured every update is rejected (fails closed).
/// An altered installer always fails.
/// </summary>
public static class UpdateVerifier
{
    /// <param name="installer">The bytes of the installer as downloaded.</param>
    /// <param name="signature">The detached Ed25519 signature published next to it (64 bytes).</param>
    public static UpdateVerdict Verify(UpdateOptions options, ReadOnlySpan<byte> installer, ReadOnlySpan<byte> signature)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.PublicKey is not { Length: Ed25519Verifier.PublicKeyLength } key)
        {
            return UpdateVerdict.NotConfigured;
        }

        return Ed25519Verifier.Verify(key, installer, signature) ? UpdateVerdict.Valid : UpdateVerdict.Invalid;
    }
}
