using Ciron.Shield.Signing;

namespace Ciron.Shield.Tests;

/// <summary>
/// The project's trust configuration (RNF-SEG-02, rule 8): a valid public key is embedded and the
/// signed-content endpoints are https. Only the public key lives here; the private key does not.
/// </summary>
public sealed class CironTrustTests
{
    [Fact]
    public void A_valid_public_key_is_configured()
    {
        Assert.True(CironTrust.IsConfigured);
        Assert.NotNull(CironTrust.ProjectPublicKey);
        Assert.Equal(Ed25519Verifier.PublicKeyLength, CironTrust.ProjectPublicKey!.Length);
        Assert.False(string.IsNullOrWhiteSpace(CironTrust.ProjectKeyId));
    }

    [Theory]
    [InlineData("trackers")]
    [InlineData("catalog")]
    [InlineData("update")]
    public void Every_signed_endpoint_is_https(string which)
    {
        var uri = which switch
        {
            "trackers" => CironTrust.TrackerListUri,
            "catalog" => CironTrust.ExtensionCatalogUri,
            _ => CironTrust.UpdateManifestUri,
        };
        Assert.Equal("https", uri.Scheme);
    }

    [Fact]
    public void The_embedded_key_rejects_a_bogus_signature()
    {
        // The private key is not in the repo, so a positive round-trip against the embedded key is
        // covered by signing in the field; here we only assert the embedded key is a usable Ed25519
        // key that rejects a 64-byte blob that is not a real signature.
        var data = "! Version: 2026-12-09\nejemplo.rastreador"u8.ToArray();
        Assert.False(Ed25519Verifier.Verify(CironTrust.ProjectPublicKey!, data, new byte[Ed25519Verifier.SignatureLength]));
    }
}
