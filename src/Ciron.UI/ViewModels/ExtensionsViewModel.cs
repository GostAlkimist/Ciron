using System.Collections.ObjectModel;
using System.Globalization;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Permissions;
using Ciron.Extensions.Runtime;
using Ciron.UI.Composition;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

/// <summary>The extension services the screen needs, bundled by the platform's composition.</summary>
public sealed record ExtensionServices(ExtensionManager Manager, ExtensionCatalog Catalog, ExtensionNetworkGate Network, ExtensionRuntime? Runtime = null, ExtensionUpdater? Updater = null);

/// <summary>One installed extension in the list, with its switches (RF-EXT-04).</summary>
public sealed partial class ExtensionItemViewModel : ViewModelBase
{
    private readonly ExtensionManager _manager;
    private readonly InstalledExtension _extension;
    private readonly bool _loading;

    public ExtensionItemViewModel(ExtensionManager manager, InstalledExtension extension)
    {
        _manager = manager;
        _extension = extension;
        _loading = true;
        Enabled = extension.Enabled;
        AccessIndex = (int)extension.SiteAccess;
        Sites = string.Join(", ", extension.SelectedSites);
        _loading = false;
        Permissions = PermissionDescriptions.Describe(extension.Manifest);
    }

    public string Id => _extension.Id;

    public string Name => _extension.Manifest.Name;

    public string VersionText => string.Format(CultureInfo.CurrentCulture, Strings.Ext_Version, _extension.Manifest.Version);

    public string Description => _extension.Manifest.Description;

    public bool HasDescription => Description.Length > 0;

    public string OriginText => _extension.IsBuiltIn ? Strings.Ext_BuiltIn : _extension.IsDeveloper ? Strings.Ext_Developer : string.Empty;

    public bool HasOrigin => OriginText.Length > 0;

    public IReadOnlyList<string> Permissions { get; }

    public string PermissionsLabel => Strings.Ext_Details;

    public string EnabledText => Strings.Ext_Enabled;

    public string EnabledName => $"{Strings.Ext_Enabled}: {Name}";

    public string AccessLabel => Strings.Ext_Access;

    public IReadOnlyList<string> AccessOptions => [Strings.Ext_Access_Requested, Strings.Ext_Access_Selected, Strings.Ext_Access_OnClick];

    public bool HasSiteAccess => _extension.Manifest.HostPermissions.Count > 0;

    public bool IsSelectedSites => AccessIndex == (int)SiteAccessMode.SelectedSites;

    public string SitesLabel => Strings.Ext_Sites;

    public string SitesSaveText => Strings.Ext_SitesSave;

    public string UninstallText => Strings.Ext_Uninstall;

    public string UninstallName => $"{Strings.Ext_Uninstall}: {Name}";

    public bool CanUninstall => !_extension.IsBuiltIn;

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedSites))]
    public partial int AccessIndex { get; set; }

    [ObservableProperty]
    public partial string Sites { get; set; } = string.Empty;

    partial void OnEnabledChanged(bool value)
    {
        if (!_loading)
        {
            _manager.SetEnabled(Id, value);
        }
    }

    partial void OnAccessIndexChanged(int value)
    {
        if (!_loading && value >= 0)
        {
            _manager.SetSiteAccess(Id, (SiteAccessMode)value, SplitSites());
        }
    }

    [RelayCommand]
    private void SaveSites() => _manager.SetSiteAccess(Id, SiteAccessMode.SelectedSites, SplitSites());

    [RelayCommand]
    private void Uninstall() => _manager.Uninstall(Id);

    private string[] SplitSites() => Sites.Split([',', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class CatalogItemViewModel(CatalogEntry entry, Func<CatalogEntry, Task> install)
{
    public string Name => entry.Name;

    public string Detail => string.IsNullOrEmpty(entry.Description)
        ? string.Format(CultureInfo.CurrentCulture, Strings.Ext_Version, entry.Version)
        : $"{entry.Description} · {string.Format(CultureInfo.CurrentCulture, Strings.Ext_Version, entry.Version)}";

    public string InstallText => Strings.Ext_Install;

    public string InstallName => $"{Strings.Ext_Install}: {entry.Name}";

    public IAsyncRelayCommand InstallCommand { get; } = new AsyncRelayCommand(() => install(entry));
}

/// <summary>
/// Extensions screen (CU-04, RF-EXT-01..04, RF-EXT-10): catalog, install with the permissions in
/// plain language first, enable/disable, site access, uninstall, developer mode and the log of
/// connections Ciron blocked (RF-EXT-08).
/// </summary>
public sealed partial class ExtensionsViewModel : ViewModelBase
{
    private readonly ExtensionServices _services;
    private static readonly Uri SampleUri = new("about:blank");
    private readonly Lazy<IReadOnlyList<SampleExtension>> _samples = new(SampleExtensions.Load);
    private byte[]? _pendingPackage;
    private bool _loading;

    public ExtensionsViewModel(ExtensionServices services)
    {
        _services = services;
        Refresh();
    }

    /// <summary>Set by the view: lets the user pick a .cxt file and returns its bytes (null if cancelled).</summary>
    public Func<Task<byte[]?>>? PickPackage { get; set; }

    public string TitleText => Strings.Ext_Title;

    public string CloseText => Strings.Ext_Close;

    public string NoneText => Strings.Ext_None;

    public string InstallFileText => Strings.Ext_InstallFile;

    public string CatalogText => Strings.Ext_Catalog;

    public string ReviewAsksText => Strings.Ext_ReviewAsks;

    public string CancelText => Strings.Ext_Cancel;

    public string DeveloperModeText => Strings.Ext_DevMode;

    public string DeveloperHelp => Strings.Ext_DevHelp;

    public string BlockedTitle => Strings.Ext_Blocked;

    public ObservableCollection<ExtensionItemViewModel> Items { get; } = [];

    public ObservableCollection<CatalogItemViewModel> CatalogItems { get; } = [];

    public ObservableCollection<string> ReviewPermissions { get; } = [];

    public ObservableCollection<string> BlockedItems { get; } = [];

    /// <summary>Extensions Ciron stopped for exceeding a limit (RF-EXT-06).</summary>
    public ObservableCollection<string> SuspendedItems { get; } = [];

    public static string SuspensionText(ExtensionSuspension suspension)
    {
        ArgumentNullException.ThrowIfNull(suspension);
        return string.Format(
            CultureInfo.CurrentCulture,
            suspension.Reason switch
            {
                "memory" => Strings.Ext_Suspended_Memory,
                "recursion" => Strings.Ext_Suspended_Recursion,
                _ => Strings.Ext_Suspended_Time,
            },
            suspension.ExtensionName);
    }

    /// <summary>Samples shipped with Ciron; offered only while developer mode is on (they are unsigned).</summary>
    public ObservableCollection<CatalogItemViewModel> SampleItems { get; } = [];

    public string SamplesTitle => Strings.Ext_Samples;

    public bool HasSamples => SampleItems.Count > 0;

    public bool IsEmpty => !Items.Any(i => i.CanUninstall); // What is part of Ciron does not count as installed by the user.

    public bool HasBlocked => BlockedItems.Count > 0;

    public bool HasCatalogItems => CatalogItems.Count > 0;

    public bool IsReviewing => _pendingPackage is not null || ReviewProblem.Length > 0;

    public bool CanConfirm => _pendingPackage is not null;

    [ObservableProperty]
    public partial bool DeveloperMode { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewProblem { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReviewNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = Strings.Ext_Install;

    public void Refresh()
    {
        _loading = true;
        DeveloperMode = _services.Manager.DeveloperMode;
        _loading = false;

        Items.Clear();
        foreach (var extension in _services.Manager.Installed)
        {
            Items.Add(new ExtensionItemViewModel(_services.Manager, extension));
        }

        SuspendedItems.Clear();
        foreach (var suspension in _services.Runtime?.Suspensions ?? [])
        {
            SuspendedItems.Add(SuspensionText(suspension));
        }

        SampleItems.Clear();
        if (DeveloperMode)
        {
            var installed = _services.Manager.Installed.Select(e => e.Manifest.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var sample in _samples.Value.Where(s => !installed.Contains(s.Name)))
            {
                SampleItems.Add(new CatalogItemViewModel(
                    new CatalogEntry(sample.Name, sample.Description, "1.0.0", SampleUri, string.Empty),
                    _ =>
                    {
                        Review(sample.Package);
                        return Task.CompletedTask;
                    }));
            }
        }

        BlockedItems.Clear();
        foreach (var blocked in _services.Network.BlockedLog.Reverse().Take(20))
        {
            BlockedItems.Add(string.Format(CultureInfo.CurrentCulture, Strings.Ext_BlockedItem, blocked.ExtensionName, blocked.Host));
        }

        RefreshPendingUpdates();
        OnPropertyChanged(string.Empty);
    }

    public void RefreshTexts() => Refresh();

    /// <summary>Shows what a package asks for. Nothing is installed until the user confirms (RF-EXT-03).</summary>
    public void Review(byte[]? package)
    {
        var review = _services.Manager.Review(package);
        ReviewPermissions.Clear();
        foreach (var line in review.Permissions)
        {
            ReviewPermissions.Add(line);
        }

        var manifest = review.Package.Manifest;
        ReviewTitle = manifest is null
            ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, Strings.Ext_Review, manifest.Name, manifest.Version);
        ReviewProblem = review.CanInstall ? string.Empty : review.Problem ?? Strings.Ext_PackageBad;
        ReviewNote = review.CanInstall && review.PermissionsChanged ? Strings.Ext_PermsChanged
            : review.CanInstall && review.NeedsDeveloperMode ? Strings.Ext_Developer
            : string.Empty;
        ConfirmText = review.Replaces is null ? Strings.Ext_Install : Strings.Ext_Update;
        _pendingPackage = review.CanInstall ? package : null;
        Message = string.Empty;
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(CanConfirm));
    }

    partial void OnDeveloperModeChanged(bool value)
    {
        if (!_loading)
        {
            _services.Manager.DeveloperMode = value;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task InstallFromFileAsync()
    {
        if (PickPackage is null)
        {
            return;
        }

        var bytes = await PickPackage();
        if (bytes is not null)
        {
            Review(bytes);
        }
    }

    [RelayCommand]
    private void ConfirmInstall()
    {
        var installed = _services.Manager.Install(_pendingPackage);
        CancelReview();
        if (installed is not null)
        {
            Message = string.Format(CultureInfo.CurrentCulture, Strings.Ext_Installed, installed.Manifest.Name);
            CatalogItems.Clear();
        }

        Refresh();
    }

    [RelayCommand]
    private void CancelReview()
    {
        _pendingPackage = null;
        ReviewProblem = string.Empty;
        ReviewTitle = string.Empty;
        ReviewNote = string.Empty;
        ReviewPermissions.Clear();
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(CanConfirm));
    }

    [RelayCommand]
    private async Task OpenCatalogAsync()
    {
        CatalogItems.Clear();
        var result = await _services.Catalog.FetchAsync();
        Message = result.Failure switch
        {
            CatalogFailure.None when result.Value!.Count == 0 => Strings.Ext_CatalogEmpty,
            CatalogFailure.None => string.Empty,
            CatalogFailure.NotConfigured => Strings.Ext_CatalogNone,
            CatalogFailure.BadSignature or CatalogFailure.BadFormat => Strings.Ext_CatalogBad,
            _ => Strings.Ext_CatalogFail,
        };
        foreach (var entry in result.Value ?? [])
        {
            CatalogItems.Add(new CatalogItemViewModel(entry, InstallFromCatalogAsync));
        }

        OnPropertyChanged(nameof(HasCatalogItems));
    }

    private async Task InstallFromCatalogAsync(CatalogEntry entry)
    {
        var package = await _services.Catalog.DownloadAsync(entry);
        if (package.IsSuccess)
        {
            Review(package.Value);
        }
        else
        {
            Message = package.Failure == CatalogFailure.BadPackageHash ? Strings.Ext_PackageBad : Strings.Ext_CatalogFail;
        }
    }

    // --- Pending extension updates (RF-EXT-12) -------------------------------------------------
    // Updates with no permission change are applied on their own; those that ask for new
    // permissions are held here so the user can read them in plain language and decide.

    public ObservableCollection<PendingUpdateViewModel> PendingUpdates { get; } = [];

    public string UpdatesTitle => Strings.Ext_Updates;

    public string CheckUpdatesText => Strings.Ext_CheckUpdates;

    public bool HasPendingUpdates => PendingUpdates.Count > 0;

    private void RefreshPendingUpdates()
    {
        PendingUpdates.Clear();
        foreach (var update in _services.Updater?.Pending ?? [])
        {
            PendingUpdates.Add(new PendingUpdateViewModel(update, AcceptUpdate, DismissUpdate));
        }

        OnPropertyChanged(nameof(HasPendingUpdates));
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (_services.Updater is null)
        {
            return;
        }

        await _services.Updater.CheckAllAsync().ConfigureAwait(true);
        RefreshPendingUpdates();
        Refresh();
        if (!HasPendingUpdates)
        {
            Message = Strings.Ext_UpdatesApplied;
        }
    }

    private void AcceptUpdate(string id)
    {
        _services.Updater?.AcceptPending(id);
        RefreshPendingUpdates();
        Refresh();
    }

    private void DismissUpdate(string id)
    {
        _services.Updater?.Dismiss(id);
        RefreshPendingUpdates();
    }
}

/// <summary>One held extension update that asks for new permissions (RF-EXT-12).</summary>
public sealed class PendingUpdateViewModel
{
    private readonly PendingExtensionUpdate _update;

    public PendingUpdateViewModel(PendingExtensionUpdate update, Action<string> accept, Action<string> dismiss)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(accept);
        ArgumentNullException.ThrowIfNull(dismiss);
        _update = update;
        AcceptCommand = new RelayCommand(() => accept(update.Id));
        DismissCommand = new RelayCommand(() => dismiss(update.Id));
    }

    public string Headline => string.Format(
        CultureInfo.CurrentCulture, Strings.Ext_UpdateItem, _update.Name, _update.FromVersion, _update.ToVersion);

    public string NewPermissions => string.Format(
        CultureInfo.CurrentCulture, Strings.Ext_UpdateNewPerms, string.Join(", ", _update.NewPermissions));

    public bool HasNewPermissions => _update.NewPermissions.Count > 0;

    public string AcceptText => Strings.Ext_UpdateAccept;

    public string DismissText => Strings.Ext_UpdateDismiss;

    public IRelayCommand AcceptCommand { get; }

    public IRelayCommand DismissCommand { get; }
}
