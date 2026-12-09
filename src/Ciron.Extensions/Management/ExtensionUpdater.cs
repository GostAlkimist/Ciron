namespace Ciron.Extensions.Management;

/// <summary>An update ready for an installed extension that is held because it asks for new permissions.</summary>
/// <param name="Id">The extension's id.</param>
/// <param name="Name">Its name, for the notice.</param>
/// <param name="FromVersion">The installed version.</param>
/// <param name="ToVersion">The version on offer.</param>
/// <param name="NewPermissions">The permissions, in plain language, that changed.</param>
public sealed record PendingExtensionUpdate(string Id, string Name, Version FromVersion, Version ToVersion, IReadOnlyList<string> NewPermissions);

public enum ExtensionUpdateOutcome
{
    /// <summary>A newer version was installed without asking (same permissions).</summary>
    Applied,

    /// <summary>A newer version is held until the user accepts the new permissions (RF-EXT-12).</summary>
    Pending,

    /// <summary>Nothing newer, or the package was not valid/trusted.</summary>
    None,
}

/// <summary>
/// Updates installed extensions automatically through the tunnel (RF-EXT-12). A newer, validly
/// signed version with the same permissions is applied without asking; one that asks for new
/// permissions is held as a <see cref="PendingExtensionUpdate"/> until the user accepts (the
/// extension keeps running on its current version meanwhile). Signatures are checked by the manager
/// (RF-EXT-02): an unsigned or altered package is never applied. The update source is injected, so
/// the caller decides where packages come from (the catalogue, through the tunnel).
/// </summary>
public sealed class ExtensionUpdater
{
    private readonly ExtensionManager _manager;
    private readonly Func<InstalledExtension, CancellationToken, Task<byte[]?>> _source;
    private readonly Dictionary<string, byte[]> _pendingPackages = new(StringComparer.Ordinal);
    private readonly List<PendingExtensionUpdate> _pending = [];
    private readonly Lock _gate = new();

    /// <param name="source">Gives the latest package for an extension (through the tunnel), or null when there is none.</param>
    public ExtensionUpdater(ExtensionManager manager, Func<InstalledExtension, CancellationToken, Task<byte[]?>> source)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(source);
        _manager = manager;
        _source = source;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<PendingExtensionUpdate> Pending
    {
        get
        {
            lock (_gate)
            {
                return _pending.ToArray();
            }
        }
    }

    /// <summary>Looks for updates for every installed, non-built-in extension and applies or holds each.</summary>
    public async Task CheckAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var extension in _manager.Installed.Where(e => !e.IsBuiltIn))
        {
            await CheckAsync(extension, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks one extension. Returns what happened.</summary>
    public async Task<ExtensionUpdateOutcome> CheckAsync(InstalledExtension extension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(extension);
        var package = await _source(extension, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return ExtensionUpdateOutcome.None;
        }

        var review = _manager.Review(package);
        // It must be a valid, installable update of this same extension, and strictly newer.
        if (!review.CanInstall || review.Replaces is null || review.Package.Manifest is null
            || review.Replaces.Id != extension.Id || review.Package.Manifest.Version <= extension.Manifest.Version)
        {
            return ExtensionUpdateOutcome.None;
        }

        if (review.PermissionsChanged)
        {
            lock (_gate)
            {
                _pendingPackages[extension.Id] = package;
                _pending.RemoveAll(p => p.Id == extension.Id);
                _pending.Add(new PendingExtensionUpdate(
                    extension.Id,
                    extension.Manifest.Name,
                    extension.Manifest.Version,
                    review.Package.Manifest.Version,
                    review.Permissions));
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return ExtensionUpdateOutcome.Pending;
        }

        _manager.Install(package); // Same permissions: applied silently (RF-EXT-12).
        return ExtensionUpdateOutcome.Applied;
    }

    /// <summary>The user accepted the new permissions: apply the held update.</summary>
    public bool AcceptPending(string id)
    {
        byte[]? package;
        lock (_gate)
        {
            if (!_pendingPackages.TryGetValue(id, out package))
            {
                return false;
            }
        }

        var installed = _manager.Install(package) is not null;
        if (installed)
        {
            Dismiss(id);
        }

        return installed;
    }

    /// <summary>The user declined (or the update no longer applies): forget the held update.</summary>
    public void Dismiss(string id)
    {
        lock (_gate)
        {
            _pendingPackages.Remove(id);
            _pending.RemoveAll(p => p.Id == id);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
