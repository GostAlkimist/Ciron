using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ciron.Extensions.Manifest;
using Ciron.Extensions.Resources;
using Ciron.Shield.Signing;

namespace Ciron.Extensions.Packaging;

public enum PackageStatus
{
    /// <summary>Signed by a key of the trusted store (the official catalog).</summary>
    Trusted,

    /// <summary>No signature.json. Only loadable in developer mode (RF-EXT-10).</summary>
    Unsigned,

    /// <summary>Correctly signed, but by a key Ciron does not trust. Only loadable in developer mode.</summary>
    UntrustedKey,

    /// <summary>The content does not match the signature: altered package. Never loadable (PV-16).</summary>
    BadSignature,

    /// <summary>Not a readable package: bad zip, too large, unsafe paths, no manifest, invalid manifest.</summary>
    Invalid,
}

/// <summary>A key allowed to sign extensions, with a short name shown to the user.</summary>
public sealed record TrustedKey(string KeyId, byte[] PublicKey);

/// <summary>
/// Keys Ciron accepts for extensions (RF-EXT-02): the official catalog key(s). The keys are public;
/// the private halves live outside the repository and outside Ciron (guide 9.2).
/// </summary>
public sealed class TrustedKeyStore
{
    private readonly Dictionary<string, TrustedKey> _keys = new(StringComparer.Ordinal);

    public TrustedKeyStore(IEnumerable<TrustedKey>? keys = null)
    {
        foreach (var key in keys ?? [])
        {
            if (key.PublicKey.Length == Ed25519Verifier.PublicKeyLength && !string.IsNullOrWhiteSpace(key.KeyId))
            {
                _keys[key.KeyId] = key;
            }
        }
    }

    /// <summary>No catalog key yet: only developer mode can load extensions.</summary>
    public static TrustedKeyStore Empty { get; } = new();

    public bool IsEmpty => _keys.Count == 0;

    public TrustedKey? Find(string? keyId) => keyId is not null && _keys.TryGetValue(keyId, out var key) ? key : null;
}

/// <summary>
/// A .cxt package: a zip with manifest.json, scripts, resources and signature.json (Ed25519).
/// The signature covers the path and SHA-256 of every file, so changing, adding or removing any
/// file breaks it (RF-EXT-02, RNF-SEG-02, PV-16).
/// </summary>
public sealed class CxtPackage
{
    public const string ManifestName = "manifest.json";
    public const string SignatureName = "signature.json";
    public const int MaxPackageBytes = 8 * 1024 * 1024;
    public const int MaxUnpackedBytes = 24 * 1024 * 1024;
    public const int MaxFiles = 500;

    private const string SigningPrefix = "ciron-cxt-v1\n";

    private CxtPackage(PackageStatus status, string? error)
    {
        Status = status;
        Error = error;
    }

    public PackageStatus Status { get; private init; }

    /// <summary>Why the package cannot be used as is, in plain language. Null when trusted.</summary>
    public string? Error { get; private init; }

    public ExtensionManifest? Manifest { get; private init; }

    public IReadOnlyList<ManifestError> ManifestErrors { get; private init; } = [];

    /// <summary>Files by path, without signature.json.</summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; private init; } = new Dictionary<string, byte[]>();

    public string? KeyId { get; private init; }

    /// <summary>SHA-256 of the signed content: identifies this exact version of the extension.</summary>
    public string ContentHash { get; private init; } = string.Empty;

    public string? Text(string path) => Files.TryGetValue(path, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;

    /// <summary>Reads and checks a package. Never throws for bad input.</summary>
    public static CxtPackage Read(byte[]? bytes, TrustedKeyStore trusted) => Read(bytes, trusted, builtIn: false);

    /// <summary>Reads a package; <paramref name="builtIn"/> is true only for extensions that are part of Ciron.</summary>
    public static CxtPackage Read(byte[]? bytes, TrustedKeyStore trusted, bool builtIn)
    {
        ArgumentNullException.ThrowIfNull(trusted);
        if (bytes is null || bytes.Length < 22)
        {
            return Invalid(ExtensionStrings.Pkg_NotZip);
        }

        if (bytes.Length > MaxPackageBytes)
        {
            return Invalid(ExtensionStrings.Pkg_TooLarge);
        }

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        byte[]? signature = null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxFiles)
            {
                return Invalid(ExtensionStrings.Pkg_TooLarge);
            }

            long total = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/'))
                {
                    continue; // Directory entry.
                }

                if (!ManifestParser.IsSafePath(entry.FullName) || files.ContainsKey(entry.FullName))
                {
                    return Invalid(string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Err_BadPath, entry.FullName));
                }

                // The declared length can lie: read with a hard limit instead of trusting it.
                using var stream = entry.Open();
                var content = ReadLimited(stream, MaxUnpackedBytes - total);
                if (content is null)
                {
                    return Invalid(ExtensionStrings.Pkg_TooLarge);
                }

                total += content.Length;
                if (entry.FullName == SignatureName)
                {
                    signature = content;
                }
                else
                {
                    files[entry.FullName] = content;
                }
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException)
        {
            return Invalid(ExtensionStrings.Pkg_NotZip);
        }

        if (!files.TryGetValue(ManifestName, out var manifestBytes))
        {
            return Invalid(ExtensionStrings.Pkg_NoManifest);
        }

        var signed = SigningPayload(files);
        var hash = Convert.ToHexStringLower(SHA256.HashData(signed));
        var (status, keyId, error) = CheckSignature(signature, signed, trusted);
        if (status == PackageStatus.BadSignature)
        {
            return new CxtPackage(status, error) { ContentHash = hash, KeyId = keyId };
        }

        var parsed = ManifestParser.Parse(Encoding.UTF8.GetString(manifestBytes), builtIn);
        if (parsed.Manifest is null)
        {
            return new CxtPackage(PackageStatus.Invalid, parsed.Errors[0].Message) { ManifestErrors = parsed.Errors, ContentHash = hash };
        }

        foreach (var file in parsed.Manifest.ReferencedFiles())
        {
            if (!files.ContainsKey(file))
            {
                var message = string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Err_MissingFile, file);
                return new CxtPackage(PackageStatus.Invalid, message) { ContentHash = hash };
            }
        }

        return new CxtPackage(status, error)
        {
            Manifest = parsed.Manifest,
            Files = files,
            KeyId = keyId,
            ContentHash = hash,
        };
    }

    /// <summary>
    /// The bytes a signature covers: a fixed prefix and one line per file, sorted by path, with the
    /// SHA-256 of its content. Public so that the signing tool (outside Ciron) builds the same bytes.
    /// </summary>
    public static byte[] SigningPayload(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var text = new StringBuilder(SigningPrefix);
        foreach (var path in files.Keys.Where(p => p != SignatureName).Order(StringComparer.Ordinal))
        {
            text.Append(Convert.ToHexStringLower(SHA256.HashData(files[path]))).Append("  ").Append(path).Append('\n');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static (PackageStatus Status, string? KeyId, string? Error) CheckSignature(byte[]? signatureFile, byte[] signed, TrustedKeyStore trusted)
    {
        if (signatureFile is null)
        {
            return (PackageStatus.Unsigned, null, ExtensionStrings.Pkg_Unsigned);
        }

        string? algorithm;
        string? keyId;
        byte[]? publicKey;
        byte[]? signature;
        try
        {
            using var document = JsonDocument.Parse(signatureFile);
            var root = document.RootElement;
            algorithm = Get(root, "algorithm");
            keyId = Get(root, "key_id");
            publicKey = Ed25519Verifier.ParseBase64(Get(root, "public_key"), Ed25519Verifier.PublicKeyLength);
            signature = Ed25519Verifier.ParseBase64(Get(root, "signature"), Ed25519Verifier.SignatureLength);
        }
        catch (JsonException)
        {
            return (PackageStatus.BadSignature, null, ExtensionStrings.Pkg_BadSignature);
        }

        if (algorithm != "Ed25519" || signature is null)
        {
            return (PackageStatus.BadSignature, keyId, ExtensionStrings.Pkg_BadSignature);
        }

        // A trusted key id always uses the key Ciron holds, never the one inside the package.
        if (trusted.Find(keyId) is { } key)
        {
            return Ed25519Verifier.Verify(key.PublicKey, signed, signature)
                ? (PackageStatus.Trusted, keyId, null)
                : (PackageStatus.BadSignature, keyId, ExtensionStrings.Pkg_BadSignature);
        }

        // Unknown signer (a developer's own key): the signature must still be consistent.
        if (publicKey is null || !Ed25519Verifier.Verify(publicKey, signed, signature))
        {
            return (PackageStatus.BadSignature, keyId, ExtensionStrings.Pkg_BadSignature);
        }

        return (PackageStatus.UntrustedKey, keyId, trusted.IsEmpty ? ExtensionStrings.Pkg_NoCatalogKey : ExtensionStrings.Pkg_UnknownKey);
    }

    private static string? Get(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static byte[]? ReadLimited(Stream stream, long limit)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static CxtPackage Invalid(string message) => new(PackageStatus.Invalid, message);
}
