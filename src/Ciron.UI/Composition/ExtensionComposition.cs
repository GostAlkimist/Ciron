using Ciron.Core.Storage;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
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
    /// Keys allowed to sign catalog extensions. Empty until the project publishes its catalog key
    /// (the private key never lives in the repository): until then only developer mode can load
    /// extensions, and the catalog reports "not available".
    /// </summary>
    public static TrustedKeyStore CatalogKeys { get; } = TrustedKeyStore.Empty;

    public static CatalogOptions Catalog { get; } = CatalogOptions.NotConfigured;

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
        return new ExtensionServices(manager, new ExtensionCatalog(Catalog, tunnelClient), network, runtime);
    }
}
