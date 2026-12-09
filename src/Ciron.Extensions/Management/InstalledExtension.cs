using Ciron.Extensions.Manifest;
using Ciron.Extensions.Packaging;

namespace Ciron.Extensions.Management;

/// <summary>Where an extension may act, as chosen by the user (RF-EXT-04).</summary>
public enum SiteAccessMode
{
    /// <summary>On every site the manifest asked for and the user accepted at install time.</summary>
    Requested,

    /// <summary>Only on the sites the user listed (always within what the manifest asked for).</summary>
    SelectedSites,

    /// <summary>Only on the current page, each time the user activates it ("solo cuando la active").</summary>
    OnClick,
}

/// <summary>An installed extension and the user's choices about it.</summary>
public sealed record InstalledExtension
{
    /// <summary>Stable identifier derived from the signer and the name (or the content, when unsigned).</summary>
    public required string Id { get; init; }

    public required ExtensionManifest Manifest { get; init; }

    public required IReadOnlyDictionary<string, byte[]> Files { get; init; }

    public required string ContentHash { get; init; }

    public string? KeyId { get; init; }

    /// <summary>Loaded through developer mode (unsigned or signed by an untrusted key).</summary>
    public bool IsDeveloper { get; init; }

    /// <summary>Part of Ciron itself (e.g. the QR detector): cannot be uninstalled, can be disabled.</summary>
    public bool IsBuiltIn { get; init; }

    public bool Enabled { get; init; } = true;

    public SiteAccessMode SiteAccess { get; init; } = SiteAccessMode.Requested;

    /// <summary>Hosts chosen by the user for <see cref="SiteAccessMode.SelectedSites"/>.</summary>
    public IReadOnlyList<string> SelectedSites { get; init; } = [];

    /// <summary>
    /// True when the extension may act on this page right now: enabled, the page matches what the
    /// manifest asked for, and the user's site-access choice allows it.
    /// </summary>
    public bool CanAccess(Uri? page, bool activatedByUser = false)
    {
        if (!Enabled || page is null || !Manifest.HostPermissions.Any(p => p.IsMatch(page)))
        {
            return false;
        }

        return SiteAccess switch
        {
            SiteAccessMode.Requested => true,
            SiteAccessMode.SelectedSites => SelectedSites.Any(site =>
                page.IdnHost.Equals(site, StringComparison.OrdinalIgnoreCase)
                || page.IdnHost.EndsWith("." + site, StringComparison.OrdinalIgnoreCase)),
            _ => activatedByUser,
        };
    }

    public string? Text(string path) => Files.TryGetValue(path, out var bytes) ? System.Text.Encoding.UTF8.GetString(bytes) : null;
}

/// <summary>
/// Where installed extensions are kept. The real one is the encrypted database (CLAUDE.md rule 7);
/// packages are stored as they were verified.
/// </summary>
public interface IExtensionRepository
{
    IReadOnlyList<StoredExtension> LoadAll();

    void Save(StoredExtension extension);

    /// <summary>Removes the extension with its package, settings and stored data (RF-EXT-04).</summary>
    void Delete(string id);

    void DeleteAll();

    bool DeveloperMode { get; set; }

    /// <summary>The user's on/off choice for an extension that is part of Ciron; null = never chosen.</summary>
    bool? GetBuiltInEnabled(string id);

    void SetBuiltInEnabled(string id, bool enabled);
}

/// <summary>What is persisted for an extension: the original package and the user's choices.</summary>
public sealed record StoredExtension(
    string Id,
    byte[] Package,
    bool IsDeveloper,
    bool Enabled,
    SiteAccessMode SiteAccess,
    IReadOnlyList<string> SelectedSites);

public sealed class InMemoryExtensionRepository : IExtensionRepository
{
    private readonly Dictionary<string, StoredExtension> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _builtIn = new(StringComparer.Ordinal);

    public bool DeveloperMode { get; set; }

    public IReadOnlyList<StoredExtension> LoadAll() => [.. _items.Values];

    public void Save(StoredExtension extension) => _items[extension.Id] = extension;

    public void Delete(string id) => _items.Remove(id);

    public void DeleteAll()
    {
        _items.Clear();
        _builtIn.Clear();
        DeveloperMode = false;
    }

    public bool? GetBuiltInEnabled(string id) => _builtIn.TryGetValue(id, out var enabled) ? enabled : null;

    public void SetBuiltInEnabled(string id, bool enabled) => _builtIn[id] = enabled;
}

/// <summary>Result of looking at a package before installing it: what the user must see and decide.</summary>
public sealed record InstallReview(
    CxtPackage Package,
    bool CanInstall,
    string? Problem,
    IReadOnlyList<string> Permissions,
    bool NeedsDeveloperMode,
    InstalledExtension? Replaces,
    bool PermissionsChanged);
