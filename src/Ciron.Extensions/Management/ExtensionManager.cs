using System.Security.Cryptography;
using System.Text;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Permissions;

namespace Ciron.Extensions.Management;

/// <summary>
/// Installs, enables, disables and removes extensions (RF-EXT-01..04, RF-EXT-10). Nothing is
/// installed without a verified signature, or developer mode, and without the user having seen the
/// permissions (<see cref="Review"/> then <see cref="Install"/>).
/// </summary>
public sealed class ExtensionManager
{
    private readonly IExtensionRepository _repository;
    private readonly TrustedKeyStore _trusted;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, InstalledExtension> _installed = new(StringComparer.Ordinal);

    public ExtensionManager(IExtensionRepository repository, TrustedKeyStore trusted)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(trusted);
        _repository = repository;
        _trusted = trusted;
        Load();
    }

    /// <summary>Raised after any change to the set of extensions or to their settings.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised with the id of an extension that was removed, so its data and rules go too.</summary>
    public event EventHandler<string>? Removed;

    public TrustedKeyStore TrustedKeys => _trusted;

    /// <summary>
    /// Developer mode (RF-EXT-10): off by default. While on, unsigned packages can be loaded and
    /// the Shield indicator shows a permanent warning. Turning it off disables developer extensions.
    /// </summary>
    public bool DeveloperMode
    {
        get => _repository.DeveloperMode;
        set
        {
            if (_repository.DeveloperMode == value)
            {
                return;
            }

            _repository.DeveloperMode = value;
            if (!value)
            {
                foreach (var extension in Installed.Where(e => e.IsDeveloper && e.Enabled))
                {
                    Update(extension with { Enabled = false }, notify: false);
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public IReadOnlyList<InstalledExtension> Installed
    {
        get
        {
            lock (_gate)
            {
                return [.. _installed.Values.OrderBy(e => e.Manifest.Name, StringComparer.CurrentCultureIgnoreCase)];
            }
        }
    }

    /// <summary>Extensions that may run: enabled, and not developer ones while developer mode is off.</summary>
    public IReadOnlyList<InstalledExtension> Active
        => [.. Installed.Where(e => e.Enabled && (!e.IsDeveloper || DeveloperMode))];

    public InstalledExtension? Find(string id)
    {
        lock (_gate)
        {
            return _installed.GetValueOrDefault(id);
        }
    }

    /// <summary>Checks a package and says what the user must accept. Installs nothing.</summary>
    public InstallReview Review(byte[]? packageBytes)
    {
        var package = CxtPackage.Read(packageBytes, _trusted);
        if (package.Manifest is null || package.Status is PackageStatus.Invalid or PackageStatus.BadSignature)
        {
            return new InstallReview(package, false, package.Error, [], false, null, false);
        }

        if (Runtime.ScriptValidator.Validate(package.Manifest, package.Files) is { } unloadable)
        {
            return new InstallReview(package, false, unloadable, [], false, null, false);
        }

        var needsDeveloper = package.Status != PackageStatus.Trusted;
        var permissions = PermissionDescriptions.Describe(package.Manifest);
        var existing = Find(IdOf(package));
        var changed = existing is not null && !permissions.SequenceEqual(PermissionDescriptions.Describe(existing.Manifest));
        if (needsDeveloper && !DeveloperMode)
        {
            return new InstallReview(package, false, package.Error, permissions, true, existing, changed);
        }

        return new InstallReview(package, true, null, permissions, needsDeveloper, existing, changed);
    }

    /// <summary>Installs (or updates) after the user accepted the review. Returns null when it cannot be installed.</summary>
    public InstalledExtension? Install(byte[]? packageBytes)
    {
        var review = Review(packageBytes);
        if (!review.CanInstall || review.Package.Manifest is null || packageBytes is null)
        {
            return null;
        }

        var extension = new InstalledExtension
        {
            Id = IdOf(review.Package),
            Manifest = review.Package.Manifest,
            Files = review.Package.Files,
            ContentHash = review.Package.ContentHash,
            KeyId = review.Package.KeyId,
            IsDeveloper = review.NeedsDeveloperMode,
            Enabled = review.Replaces?.Enabled ?? true,
            SiteAccess = review.Replaces?.SiteAccess ?? SiteAccessMode.Requested,
            SelectedSites = review.Replaces?.SelectedSites ?? [],
        };
        lock (_gate)
        {
            _installed[extension.Id] = extension;
        }

        _repository.Save(new StoredExtension(extension.Id, packageBytes, extension.IsDeveloper, extension.Enabled, extension.SiteAccess, extension.SelectedSites));
        Changed?.Invoke(this, EventArgs.Empty);
        return extension;
    }

    /// <summary>Registers an extension that ships inside Ciron (RF-QR-06). It is not stored and cannot be removed.</summary>
    public InstalledExtension AddBuiltIn(string id, byte[] packageBytes, bool enabled = true)
    {
        var package = CxtPackage.Read(packageBytes, _trusted, builtIn: true);
        if (package.Manifest is null || package.Status is PackageStatus.Invalid or PackageStatus.BadSignature)
        {
            throw new InvalidOperationException("Built-in extension is not valid: " + package.Error);
        }

        var extension = new InstalledExtension
        {
            Id = id,
            Manifest = package.Manifest,
            Files = package.Files,
            ContentHash = package.ContentHash,
            IsBuiltIn = true,
            Enabled = _repository.GetBuiltInEnabled(id) ?? enabled, // The user's earlier choice wins.
        };
        lock (_gate)
        {
            _installed[id] = extension;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return extension;
    }

    public bool SetEnabled(string id, bool enabled)
        => Find(id) is { } extension && Update(extension with { Enabled = enabled });

    /// <summary>Changes where the extension may act. Selected sites outside what the manifest asked for are dropped.</summary>
    public bool SetSiteAccess(string id, SiteAccessMode mode, IEnumerable<string>? selectedSites = null)
    {
        if (Find(id) is not { } extension)
        {
            return false;
        }

        var sites = (selectedSites ?? [])
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s.Length > 0 && Uri.CheckHostName(s) != UriHostNameType.Unknown
                        && extension.Manifest.HostPermissions.Any(p => p.MatchesHost(s)))
            .Distinct()
            .ToList();
        return Update(extension with { SiteAccess = mode, SelectedSites = sites });
    }

    /// <summary>Uninstalls: package, settings, stored data and rules are removed (RF-EXT-04).</summary>
    public bool Uninstall(string id)
    {
        lock (_gate)
        {
            if (!_installed.TryGetValue(id, out var extension) || extension.IsBuiltIn)
            {
                return false;
            }

            _installed.Remove(id);
        }

        _repository.Delete(id);
        Removed?.Invoke(this, id);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>"Borrar todo" (RF-FAV-03): every installed extension and developer mode are gone.</summary>
    public void RemoveAll()
    {
        List<string> removed;
        lock (_gate)
        {
            removed = [.. _installed.Values.Where(e => !e.IsBuiltIn).Select(e => e.Id)];
            foreach (var id in removed)
            {
                _installed.Remove(id);
            }

            // What is part of Ciron stays, as on a fresh install: turned on.
            foreach (var builtIn in _installed.Values.Where(e => e.IsBuiltIn && !e.Enabled).ToList())
            {
                _installed[builtIn.Id] = builtIn with { Enabled = true };
            }
        }

        _repository.DeleteAll();
        foreach (var id in removed)
        {
            Removed?.Invoke(this, id);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Same signer and name = same extension (an update); unsigned packages are identified by name only.</summary>
    public static string IdOf(CxtPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var source = $"{package.KeyId ?? "unsigned"}\n{package.Manifest?.Name}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..32];
    }

    private bool Update(InstalledExtension extension, bool notify = true)
    {
        lock (_gate)
        {
            _installed[extension.Id] = extension;
        }

        if (extension.IsBuiltIn)
        {
            _repository.SetBuiltInEnabled(extension.Id, extension.Enabled);
        }
        else if (_repository.LoadAll().FirstOrDefault(s => s.Id == extension.Id) is { } stored)
        {
            _repository.Save(stored with { Enabled = extension.Enabled, SiteAccess = extension.SiteAccess, SelectedSites = extension.SelectedSites });
        }

        if (notify)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    private void Load()
    {
        foreach (var stored in _repository.LoadAll())
        {
            // Every start verifies again: a package changed on disk, or signed by a key that is no
            // longer trusted, does not come back (RF-EXT-02).
            var package = CxtPackage.Read(stored.Package, _trusted);
            if (package.Manifest is null || package.Status is PackageStatus.Invalid or PackageStatus.BadSignature)
            {
                continue;
            }

            var developer = package.Status != PackageStatus.Trusted;
            _installed[stored.Id] = new InstalledExtension
            {
                Id = stored.Id,
                Manifest = package.Manifest,
                Files = package.Files,
                ContentHash = package.ContentHash,
                KeyId = package.KeyId,
                IsDeveloper = developer,
                Enabled = stored.Enabled,
                SiteAccess = stored.SiteAccess,
                SelectedSites = stored.SelectedSites,
            };
        }
    }
}
