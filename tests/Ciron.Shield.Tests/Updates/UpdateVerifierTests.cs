using Ciron.Shield.Updates;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Ciron.Shield.Tests.Updates;

/// <summary>An update installer is installed only with Arcasoft's valid signature; an altered one is rejected (RF-ACT-01).</summary>
public class UpdateVerifierTests
{
    private static (byte[] PublicKey, Func<byte[], byte[]> Sign) NewKey()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var publicKey = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        byte[] Sign(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.Init(forSigning: true, pair.Private);
            signer.BlockUpdate(data, 0, data.Length);
            return signer.GenerateSignature();
        }

        return (publicKey, Sign);
    }

    private static UpdateOptions Options(byte[] key) => new(new Uri("https://actualizaciones.arcasoft.example/manifest.json"), key);

    [Fact]
    public void A_correctly_signed_installer_is_valid()
    {
        var (key, sign) = NewKey();
        var installer = new byte[] { 1, 2, 3, 4, 5 };
        var options = Options(key);

        Assert.True(options.IsConfigured);
        Assert.Equal(UpdateVerdict.Valid, UpdateVerifier.Verify(options, installer, sign(installer)));
    }

    [Fact]
    public void An_altered_installer_is_rejected()
    {
        var (key, sign) = NewKey();
        var installer = new byte[] { 1, 2, 3, 4, 5 };
        var signature = sign(installer);
        var tampered = (byte[])installer.Clone();
        tampered[0] = 9;

        Assert.Equal(UpdateVerdict.Invalid, UpdateVerifier.Verify(Options(key), tampered, signature));
    }

    [Fact]
    public void An_installer_signed_by_another_key_is_rejected()
    {
        var (key, _) = NewKey();
        var (_, signOther) = NewKey();
        var installer = new byte[] { 10, 20, 30 };

        Assert.Equal(UpdateVerdict.Invalid, UpdateVerifier.Verify(Options(key), installer, signOther(installer)));
    }

    [Fact]
    public void Without_a_configured_key_no_update_is_trusted()
    {
        Assert.False(UpdateOptions.NotConfigured.IsConfigured);
        Assert.Equal(UpdateVerdict.NotConfigured, UpdateVerifier.Verify(UpdateOptions.NotConfigured, [1, 2, 3], new byte[64]));
    }

    [Fact]
    public void The_webview_advice_points_to_an_update_and_never_names_android()
    {
        Assert.Equal(Uri.UriSchemeHttps, WebViewAdvice.ProxyOverrideMissing.UpdateUri!.Scheme);
        Assert.DoesNotContain("Android", WebViewAdvice.ProxyOverrideMissing.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(WebViewAdvice.ProxyOverrideMissing.Reason);
    }
}
