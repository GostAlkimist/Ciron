using System.Security.Cryptography;
using System.Text.Json;
using Ciron.Shield.Signing;

namespace Ciron.Extensions.Management;

/// <summary>Where the official catalog lives and the key that signs its index. Both are public values.</summary>
public sealed record CatalogOptions(Uri? IndexUri, byte[]? PublicKey)
{
    /// <summary>No catalog yet: the project has not published its address and key.</summary>
    public static CatalogOptions NotConfigured { get; } = new(null, null);

    public bool IsConfigured => IndexUri is { Scheme: "https" } && PublicKey is { Length: Ed25519Verifier.PublicKeyLength };
}

public sealed record CatalogEntry(string Name, string Description, string Version, Uri PackageUri, string Sha256);

public enum CatalogFailure
{
    None,
    NotConfigured,
    TunnelNotReady,
    Download,
    BadSignature,
    BadFormat,
    BadPackageHash,
}

public sealed record CatalogResult<T>(T? Value, CatalogFailure Failure)
{
    public bool IsSuccess => Failure == CatalogFailure.None;
}

/// <summary>
/// The official catalog of extensions (RF-EXT-01, CU-04). The index is downloaded through the
/// Shield's tunnel and accepted only with a valid Ed25519 signature (RI-COM-03); each package must
/// match the SHA-256 the index announces and then passes the normal package verification
/// (RF-EXT-02). Nothing identifies the user: plain GET requests, no cookies, no parameters.
/// </summary>
public sealed class ExtensionCatalog(CatalogOptions options, Func<HttpClient?> tunnelClient)
{
    public const int MaxIndexBytes = 512 * 1024;

    public bool IsConfigured => options.IsConfigured;

    public async Task<CatalogResult<IReadOnlyList<CatalogEntry>>> FetchAsync(CancellationToken cancellationToken = default)
    {
        if (!options.IsConfigured)
        {
            return Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.NotConfigured);
        }

        using var client = tunnelClient();
        if (client is null)
        {
            return Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.TunnelNotReady);
        }

        byte[]? index;
        byte[]? signatureFile;
        try
        {
            index = await DownloadAsync(client, options.IndexUri!, MaxIndexBytes, cancellationToken);
            signatureFile = await DownloadAsync(client, new Uri(options.IndexUri!.AbsoluteUri + ".sig"), 1024, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException)
        {
            return Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.Download);
        }

        if (index is null || signatureFile is null)
        {
            return Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.Download);
        }

        var signature = Ed25519Verifier.ParseBase64(System.Text.Encoding.ASCII.GetString(signatureFile).Trim(), Ed25519Verifier.SignatureLength);
        if (signature is null || !Ed25519Verifier.Verify(options.PublicKey!, index, signature))
        {
            return Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.BadSignature);
        }

        return Parse(index) is { } entries
            ? new CatalogResult<IReadOnlyList<CatalogEntry>>(entries, CatalogFailure.None)
            : Fail<IReadOnlyList<CatalogEntry>>(CatalogFailure.BadFormat);
    }

    /// <summary>Downloads a package of the catalog. The bytes still go through <see cref="ExtensionManager.Review"/>.</summary>
    public async Task<CatalogResult<byte[]>> DownloadAsync(CatalogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var client = tunnelClient();
        if (client is null)
        {
            return Fail<byte[]>(CatalogFailure.TunnelNotReady);
        }

        byte[]? package;
        try
        {
            package = await DownloadAsync(client, entry.PackageUri, Packaging.CxtPackage.MaxPackageBytes, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException)
        {
            return Fail<byte[]>(CatalogFailure.Download);
        }

        if (package is null)
        {
            return Fail<byte[]>(CatalogFailure.Download);
        }

        return Convert.ToHexStringLower(SHA256.HashData(package)) == entry.Sha256.ToLowerInvariant()
            ? new CatalogResult<byte[]>(package, CatalogFailure.None)
            : Fail<byte[]>(CatalogFailure.BadPackageHash);
    }

    private static IReadOnlyList<CatalogEntry>? Parse(byte[] index)
    {
        try
        {
            using var document = JsonDocument.Parse(index);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("extensions", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var entries = new List<CatalogEntry>();
            foreach (var item in array.EnumerateArray())
            {
                var name = Get(item, "name");
                var version = Get(item, "version");
                var sha = Get(item, "sha256");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version) || sha is not { Length: 64 }
                    || !Uri.TryCreate(Get(item, "package"), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                {
                    continue; // An entry Ciron cannot use is left out; the rest of the catalog still works.
                }

                entries.Add(new CatalogEntry(name.Trim(), (Get(item, "description") ?? string.Empty).Trim(), version.Trim(), uri, sha));
            }

            return entries;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Get(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static async Task<byte[]?> DownloadAsync(HttpClient client, Uri uri, int limit, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static CatalogResult<T> Fail<T>(CatalogFailure failure) => new(default, failure);
}
