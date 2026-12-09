using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ciron.Extensions.Packaging;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Ciron.Tests.Fakes;

/// <summary>A throw-away Ed25519 key pair for tests. Real signing keys never enter the repository.</summary>
internal sealed class TestSigningKey
{
    private readonly Ed25519PrivateKeyParameters _private;

    public TestSigningKey(string keyId = "test-catalog")
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        _private = (Ed25519PrivateKeyParameters)pair.Private;
        PublicKey = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        KeyId = keyId;
    }

    public string KeyId { get; }

    public byte[] PublicKey { get; }

    public TrustedKey Trusted => new(KeyId, PublicKey);

    public byte[] Sign(byte[] data)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, _private);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }
}

/// <summary>Builds .cxt packages for tests and samples.</summary>
internal sealed class CxtBuilder
{
    public const string MinimalManifest = """
        { "manifest_version": 3, "name": "Prueba", "version": "1.0.0", "ciron": { "min_version": "0.1" } }
        """;

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public CxtBuilder(string manifest = MinimalManifest)
    {
        File("manifest.json", manifest);
    }

    public CxtBuilder File(string path, string content)
    {
        _files[path] = Encoding.UTF8.GetBytes(content);
        return this;
    }

    public CxtBuilder File(string path, byte[] content)
    {
        _files[path] = content;
        return this;
    }

    public byte[] BuildUnsigned() => Zip(_files);

    public byte[] BuildSigned(TestSigningKey key, bool includePublicKey = true)
    {
        var signature = key.Sign(CxtPackage.SigningPayload(_files));
        var files = new Dictionary<string, byte[]>(_files, StringComparer.Ordinal)
        {
            ["signature.json"] = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string?>
            {
                ["algorithm"] = "Ed25519",
                ["key_id"] = key.KeyId,
                ["public_key"] = includePublicKey ? Convert.ToBase64String(key.PublicKey) : null,
                ["signature"] = Convert.ToBase64String(signature),
            }),
        };
        return Zip(files);
    }

    /// <summary>Replaces one file inside an already built package, keeping its signature as it was.</summary>
    public static byte[] Tamper(byte[] package, string path, string newContent)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read))
        {
            foreach (var entry in zip.Entries)
            {
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                files[entry.FullName] = buffer.ToArray();
            }
        }

        files[path] = Encoding.UTF8.GetBytes(newContent);
        return Zip(files);
    }

    public static byte[] Zip(IReadOnlyDictionary<string, byte[]> files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                var entry = zip.CreateEntry(path, CompressionLevel.Fastest);
                using var stream = entry.Open();
                stream.Write(content);
            }
        }

        return buffer.ToArray();
    }
}
