using Ciron.Core.Storage;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
using Ciron.Shield.Signing;
using Ciron.UI.ViewModels;

namespace Ciron.UI.Composition;

/// <summary>
/// Builds the extension services for a platform. Installed extensions live in the encrypted
/// database (CLAUDE.md rule 7); without it they are kept only for this run. Every network use
/// (catalog and extensions' own requests) goes through the Shield tunnel client or not at all.
/// </summary>
public static class ExtensionComposition
{
    /// <summary>
    /// Keys allowed to sign catalog extensions: the project's public key (<see cref="CironTrust"/>).
    /// The private key never lives in the repository. Empty until the key is configured, and then
    /// only developer mode can load extensions and the catalog reports "not available".
    /// </summary>
    public static TrustedKeyStore CatalogKeys { get; } = CironTrust.ProjectPublicKey is { } key
        ? new TrustedKeyStore([new TrustedKey(CironTrust.ProjectKeyId, key)])
        : TrustedKeyStore.Empty;

    public static CatalogOptions Catalog { get; } = CironTrust.ProjectPublicKey is { } catalogKey
        ? new CatalogOptions(CironTrust.ExtensionCatalogUri, catalogKey)
        : CatalogOptions.NotConfigured;

    public static ExtensionServices Create(CironStorage? storage, Func<HttpClient?> tunnelClient)
    {
        ArgumentNullException.ThrowIfNull(tunnelClient);
        IExtensionRepository repository = storage is null
            ? new InMemoryExtensionRepository()
            : new DatabaseExtensionRepository(storage.Database);
        IExtensionDataStore data = storage is null
            ? new InMemoryExtensionDataStore()
            : new DatabaseExtensionDataStore(storage.Database);
        var manager = new ExtensionManager(repository, CatalogKeys);
        var network = new ExtensionNetworkGate(tunnelClient);
        var runtime = new ExtensionRuntime(manager, data, network);
        var catalog = new ExtensionCatalog(Catalog, tunnelClient);
        var updater = new ExtensionUpdater(manager, (extension, token) => DownloadNewerAsync(catalog, extension, token));
        return new ExtensionServices(manager, catalog, network, runtime, updater);
    }

    /// <summary>
    /// Offers the updater the newest catalog package for an installed extension. The catalog is
    /// signed and fetched through the tunnel; the bytes still pass the updater's own review before
    /// anything is installed (RF-EXT-12). Returns null when there is no catalog or no newer version.
    /// </summary>
    private static async Task<byte[]?> DownloadNewerAsync(ExtensionCatalog catalog, InstalledExtension extension, CancellationToken cancellationToken)
    {
        var index = await catalog.FetchAsync(cancellationToken).ConfigureAwait(false);
        if (!index.IsSuccess || index.Value is null)
        {
            return null;
        }

        var entry = index.Value.FirstOrDefault(e =>
            string.Equals(e.Name, extension.Manifest.Name, StringComparison.OrdinalIgnoreCase)
            && Version.TryParse(e.Version, out var version)
            && version > extension.Manifest.Version);
        if (entry is null)
        {
            return null;
        }

        var download = await catalog.DownloadAsync(entry, cancellationToken).ConfigureAwait(false);
        return download.IsSuccess ? download.Value : null;
    }
}
