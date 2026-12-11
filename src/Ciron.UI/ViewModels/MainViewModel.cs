using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Extensions.Management;
using Ciron.Personalization;
using Ciron.Shield;
using Ciron.Shield.Network;
using Ciron.Shield.Updates;
using Ciron.UI.Appearance;
using Ciron.UI.Platform;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

/// <summary>
/// The browser screen: address bar, navigation buttons, tabs and Shield indicator (P1.1).
/// Talks to the web engine only through <see cref="BrowserSession"/> (RES-02).
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    public const string HomeAddress = "https://check.torproject.org/";

    /// <summary>Shortcut for the bundled fingerprint test page (PV-06/PV-07).</summary>
    public const string FingerprintShortcut = "huella";

    public const string FingerprintAddress = "https://appassets.androidplatform.net/assets/leak-pages/fingerprint.html";

    /// <summary>Shortcut for the bundled WebRTC leak page (PV-03).</summary>
    public const string WebRtcShortcut = "webrtc";

    public const string WebRtcAddress = "https://appassets.androidplatform.net/assets/leak-pages/webrtc.html";

    /// <summary>Shortcut for the bundled persistence page (PV-09).</summary>
    public const string PersistenceShortcut = "persistencia";

    public const string PersistenceAddress = "https://appassets.androidplatform.net/assets/leak-pages/persistencia.html";

    /// <summary>Shortcut for the bundled tracker page (PV-10).</summary>
    public const string TrackersShortcut = "rastreadores";

    public const string TrackersAddress = "https://appassets.androidplatform.net/assets/leak-pages/rastreadores.html";

    private readonly BrowserSession? _session;
    private readonly IShareService? _share;
    private readonly IQrScanner? _scanner;
    private readonly IExternalLinks? _externalLinks;
    private readonly IExternalOpener? _externalOpener;
    private readonly WebViewAdvice? _webViewAdvice;
    private readonly PreferencesService? _preferences;
    private readonly ExtensionManager? _extensionManager;
    private bool _started;
    private bool _startFailed;
    private bool _editingAddress;

    public MainViewModel()
        : this(null, null)
    {
    }

    public MainViewModel(
        BrowserSession? session,
        IBrowserSurface? surface,
        IShareService? share = null,
        IQrScanner? scanner = null,
        IExternalLinks? externalLinks = null,
        PreferencesService? preferences = null,
        CironStorage? storage = null,
        ExtensionServices? extensions = null,
        WebViewAdvice? webViewAdvice = null,
        IExternalOpener? externalOpener = null)
    {
        _externalOpener = externalOpener;
        _webViewAdvice = webViewAdvice;
        if (extensions is not null)
        {
            _extensionManager = extensions.Manager;
            Extensions = new ExtensionsViewModel(extensions);
            extensions.Manager.Changed += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                Extensions.Refresh();
                UpdateShieldText(); // Developer mode shows in the indicator (RF-EXT-10).
            });
            if (session is not null)
            {
                session.Erasing += (_, _) => extensions.Manager.RemoveAll(); // RF-FAV-03
                ConnectExtensionRuntime(extensions, session);
            }
        }

        _preferences = preferences;
        if (storage is not null && session is not null)
        {
            Favorites = new FavoritesViewModel(
                storage.Favorites,
                () => (session.Tabs.Active?.Title ?? string.Empty, session.GetShareableUri()),
                uri => _ = OpenFromLibraryAsync(uri));
            History = new HistoryViewModel(storage.History, uri => _ = OpenFromLibraryAsync(uri));
            storage.Favorites.Changed += (_, _) => Dispatcher.UIThread.Post(Favorites.Refresh);
        }

        if (session?.Downloads is { } downloads)
        {
            Downloads = new DownloadsViewModel(downloads, externalOpener);
            downloads.Changed += (_, _) => Dispatcher.UIThread.Post(Downloads.Refresh);
        }

        _session = session;
        _share = share;
        _scanner = scanner;
        _externalLinks = externalLinks;
        if (_externalLinks is not null)
        {
            _externalLinks.LinkReceived += (_, _) => Dispatcher.UIThread.Post(CheckPendingExternalLink);
        }
        Surface = surface;

        if (_session is not null)
        {
            _session.Shield.StatusChanged += (_, _) => Dispatcher.UIThread.Post(UpdateShieldText);
            _session.Tabs.TabsChanged += (_, _) => Dispatcher.UIThread.Post(RefreshTabs);
            _session.Tabs.ActiveChanged += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                _editingAddress = false;
                RefreshTabs();
                if (_session.Shield.Status != ShieldStatus.Connecting)
                {
                    UpdateShieldText(); // The indicator also reflects the site of the active tab.
                }
            });
            _session.NavigationCompleted += (_, e) => Dispatcher.UIThread.Post(() =>
            {
                PageText = e.IsSuccess ? string.Empty : string.Format(CultureInfo.CurrentCulture, Strings.Nav_Failed, e.Uri?.Host);
                ShowToolbar(); // A new page always starts with the toolbar in view.
            });
            _session.PageScrolled += (_, y) => Dispatcher.UIThread.Post(() => OnPageScrolled(y));
        }

        if (_session is not null)
        {
            ShieldPanel = new ShieldPanelViewModel(_session);
            _session.TrackerBlocked += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (IsShieldPanelOpen)
                {
                    ShieldPanel.RefreshTrackers();
                }
            });
            _session.SiteShield.Changed += (_, _) => Dispatcher.UIThread.Post(UpdateShieldText);
        }

        if (_session?.NetworkSettings is { } network)
        {
            Network = new NetworkSettingsViewModel(network, proxy => _session.TestProxyAsync(proxy), ApplyNetworkAsync);
        }

        if (_preferences is not null)
        {
            Settings = new SettingsViewModel(_preferences);
            _preferences.Changed += (_, _) => Dispatcher.UIThread.Post(ApplyPreferences);
            ApplyPreferences();
        }

        UpdateShieldText();
    }

    /// <summary>Extensions screen (CU-04), or null where extensions are not available.</summary>
    public ExtensionsViewModel? Extensions { get; }

    public bool HasExtensions => Extensions is not null;

    public string ExtensionsName => Strings.Menu_Extensions;

    /// <summary>Permanent warning while developer mode is on (RF-EXT-10); empty otherwise.</summary>
    public string DeveloperWarning => _extensionManager is { DeveloperMode: true } ? Strings.Ext_DevWarning : string.Empty;

    public bool HasDeveloperWarning => DeveloperWarning.Length > 0;

    [ObservableProperty]
    public partial bool IsExtensionsOpen { get; set; }

    partial void OnIsExtensionsOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    [RelayCommand]
    private void ToggleExtensions()
    {
        var open = !IsExtensionsOpen;
        CloseOverlays();
        IsExtensionsOpen = open;
        if (open)
        {
            Extensions?.Refresh();
        }
    }

    /// <summary>Favorites (RF-FAV-01), or null where there is no encrypted store.</summary>
    public FavoritesViewModel? Favorites { get; }

    /// <summary>History (RF-FAV-02), or null where there is no encrypted store.</summary>
    public HistoryViewModel? History { get; }

    public bool HasLibrary => Favorites is not null;

    public string FavoritesName => Strings.Menu_Favorites;

    public string HistoryName => Strings.Menu_History;

    public string EraseButtonText => Strings.Erase_Button;

    public string EraseHelpText => Strings.Erase_Help;

    public string EraseQuestionText => Strings.Erase_Question;

    public string EraseConfirmText => Strings.Erase_Confirm;

    public string EraseCancelText => Strings.Erase_Cancel;

    public string DataSectionText => Strings.Set_Data;

    [ObservableProperty]
    public partial bool IsFavoritesOpen { get; set; }

    [ObservableProperty]
    public partial bool IsHistoryOpen { get; set; }

    /// <summary>"Borrar todo" asks before acting (RF-FAV-03).</summary>
    [ObservableProperty]
    public partial bool IsEraseConfirmOpen { get; set; }

    partial void OnIsFavoritesOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    partial void OnIsHistoryOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    [RelayCommand]
    private void ToggleFavorites()
    {
        var open = !IsFavoritesOpen;
        CloseOverlays();
        IsFavoritesOpen = open;
        if (open)
        {
            Favorites?.Refresh();
        }
    }

    [RelayCommand]
    private void ToggleHistory()
    {
        var open = !IsHistoryOpen;
        CloseOverlays();
        IsHistoryOpen = open;
        if (open)
        {
            History?.Refresh();
        }
    }

    [RelayCommand]
    private void AskErase() => IsEraseConfirmOpen = true;

    [RelayCommand]
    private void CancelErase() => IsEraseConfirmOpen = false;

    /// <summary>"Borrar todo" confirmed: Ciron goes back to a fresh install (RF-FAV-03).</summary>
    [RelayCommand]
    private async Task EraseEverythingAsync()
    {
        IsEraseConfirmOpen = false;
        if (_session is null)
        {
            return;
        }

        CloseOverlays();
        await _session.EraseEverythingAsync();
        _preferences?.Reset();
        if (_externalLinks is not null)
        {
            ExternalLinksEnabled = false;
        }

        Favorites?.Refresh();
        History?.Refresh();
        RefreshTabs();
        PageText = Strings.Erase_Done;
    }

    private async Task OpenFromLibraryAsync(Uri uri)
    {
        CloseOverlays();
        if (_session is not null)
        {
            await _session.OpenTabAsync(uri);
        }
    }

    /// <summary>Settings screen (CU-05), or null where preferences are not available.</summary>
    public SettingsViewModel? Settings { get; }

    public bool HasSettings => Settings is not null;

    public string SettingsName => Strings.Menu_Settings;

    public string ReaderName => Strings.Menu_Reader;

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    /// <summary>Where the address bar sits (RF-PER-01; bottom by default on Android).</summary>
    [ObservableProperty]
    public partial Avalonia.Controls.Dock ToolbarDock { get; set; } = Avalonia.Controls.Dock.Bottom;

    /// <summary>
    /// True while the toolbar is hidden to give the page more room (RNF-USA-02). Set as the page
    /// is scrolled down and cleared on scroll up, at the top, or when any sheet is open.
    /// </summary>
    [ObservableProperty]
    public partial bool ToolbarCollapsed { get; set; }

    private int _lastScrollY;

    // Hide the toolbar when scrolling down past a small threshold; show it on scroll up or near the
    // top (RNF-USA-02). A sheet can only be opened from a visible toolbar and the hidden page never
    // scrolls, so the bar is always in view while a sheet is open without a special case here.
    private void OnPageScrolled(int y)
    {
        const int Threshold = 24; // Ignore tiny jitter so the bar does not flicker.
        if (y <= Threshold)
        {
            ToolbarCollapsed = false;
        }
        else if (y > _lastScrollY + Threshold)
        {
            ToolbarCollapsed = true;
        }
        else if (y < _lastScrollY - Threshold)
        {
            ToolbarCollapsed = false;
        }

        _lastScrollY = y;
    }

    private void ShowToolbar()
    {
        _lastScrollY = 0;
        ToolbarCollapsed = false;
    }

    /// <summary>Scale of Ciron's own interface (RF-PER-04). Pages are not zoomed.</summary>
    [ObservableProperty]
    public partial double InterfaceScale { get; set; } = 1.0;

    [ObservableProperty]
    public partial bool HighContrast { get; set; }

    partial void OnIsSettingsOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    /// <summary>
    /// Applies the user's preferences at once, without restart (RF-PER-01). Only Ciron's interface
    /// and Ciron's own choices change; nothing a site can read does (CLAUDE.md rule 9, PV-13).
    /// </summary>
    private void ApplyPreferences()
    {
        if (_preferences is null)
        {
            return;
        }

        var p = _preferences.Current;
        PreferencesApplier.ApplyLook(Avalonia.Application.Current, p);
        ToolbarDock = p.Toolbar == ToolbarPosition.Top ? Avalonia.Controls.Dock.Top : Avalonia.Controls.Dock.Bottom;
        InterfaceScale = p.TextScale;
        HighContrast = p.HighContrast;
        if (_session is not null)
        {
            _session.DataSaver = p.DataSaver;
            _session.PageDarkening = p.DarkenPages;
            var engine = p.CurrentSearchEngine;
            _session.SetSearchEngine(new SearchEngine(engine.Name, engine.Template));
        }

        if (PreferencesApplier.ApplyLanguage(p.Language))
        {
            // Every text is read again in the new language (RF-PER-07).
            OnPropertyChanged(string.Empty);
            Settings?.RefreshTexts();
            Favorites?.RefreshTexts();
            History?.RefreshTexts();
            Extensions?.RefreshTexts();
            ShieldPanel?.RefreshTexts();
            Network?.RefreshTexts();
            UpdateShieldText();
            RefreshTabs();
        }
    }

    /// <summary>The home page of the user's choice, decided each time a home tab opens (RF-PER-03).</summary>
    private HomePage BuildHome()
    {
        if (_preferences is null)
        {
            return HomePage.At(new Uri(HomeAddress));
        }

        var p = _preferences.Current;
        return p.HomePage switch
        {
            HomePageKind.Url when Uri.TryCreate(p.HomeUrl, UriKind.Absolute, out var uri) => HomePage.At(uri),
            HomePageKind.Blank => HomePage.Local(StartPage.BuildBlank()),
            _ => HomePage.Local(StartPage.BuildQuickLinks(p.QuickLinks.Select(l => (l.Title, l.Address)))),
        };
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        var open = !IsSettingsOpen;
        CloseOverlays();
        IsSettingsOpen = open;
        if (open)
        {
            Settings?.Load();
        }
    }

    /// <summary>Shows the main text of the page without ads or menus (RF-NAV-07).</summary>
    [RelayCommand]
    private async Task ReaderAsync()
    {
        CloseOverlays();
        if (_session is null)
        {
            return;
        }

        PageText = await _session.ShowReaderAsync() ? string.Empty : Strings.Reader_None;
    }

    /// <summary>Downloads (RF-NAV-08), or null where the platform has no download manager.</summary>
    public DownloadsViewModel? Downloads { get; }

    public bool HasDownloads => Downloads is not null;

    public string DownloadsName => Strings.Menu_Downloads;

    [ObservableProperty]
    public partial bool IsDownloadsOpen { get; set; }

    partial void OnIsDownloadsOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    [RelayCommand]
    private void ToggleDownloads()
    {
        var open = !IsDownloadsOpen;
        CloseOverlays();
        IsDownloadsOpen = open;
        if (open)
        {
            Downloads?.Refresh();
        }
    }

    /// <summary>RF-ACT-02: warning shown when the system WebView must be updated; empty when it is fine.</summary>
    public string WebViewUpdateText => _webViewAdvice?.Reason ?? string.Empty;

    public bool HasWebViewUpdate => _webViewAdvice is not null;

    public string WebViewUpdateActionText => Strings.WebViewUpdate_Action;

    [RelayCommand]
    private void UpdateWebView()
    {
        if (_webViewAdvice?.UpdateUri is { } uri)
        {
            _externalOpener?.OpenExternal(uri);
        }
    }

    private void CloseOverlays()
    {
        IsMenuOpen = false;
        IsTabListOpen = false;
        IsNetworkOpen = false;
        IsShieldPanelOpen = false;
        IsSettingsOpen = false;
        IsFavoritesOpen = false;
        IsHistoryOpen = false;
        IsExtensionsOpen = false;
        IsDownloadsOpen = false;
        IsEraseConfirmOpen = false;
        LinkCheck = null;
    }

    /// <summary>Network settings of the Shield, or null where the platform offers no choice.</summary>
    public NetworkSettingsViewModel? Network { get; }

    public bool HasNetworkSettings => Network is not null;

    public string NetworkOpenName => Strings.Net_Open;

    public string NetworkCloseName => Strings.Net_Close;

    [ObservableProperty]
    public partial bool IsNetworkOpen { get; set; }

    [ObservableProperty]
    public partial bool IsMenuOpen { get; set; }

    /// <summary>The Shield summary (CU-03), or null without a session.</summary>
    public ShieldPanelViewModel? ShieldPanel { get; }

    [ObservableProperty]
    public partial bool IsShieldPanelOpen { get; set; }

    /// <summary>Icon of the indicator: a different shape per state, not only a colour (RI-UI-03).</summary>
    [ObservableProperty]
    public partial string ShieldGlyph { get; set; } = "○";

    /// <summary>Spoken name of the indicator for screen readers.</summary>
    [ObservableProperty]
    public partial string ShieldIndicatorName { get; set; } = string.Empty;

    /// <summary>Shield is Active (protected). Tints the badge; never the only signal (RI-UI-03).</summary>
    [ObservableProperty]
    public partial bool ShieldIsActive { get; set; }

    /// <summary>Shield is connecting or inactive. Shows the badge as "working".</summary>
    [ObservableProperty]
    public partial bool ShieldIsBusy { get; set; } = true;

    /// <summary>Shield is Blocked (no navigation). Shows the badge as an alert.</summary>
    [ObservableProperty]
    public partial bool ShieldIsBlocked { get; set; }

    public string PanelCloseName => Strings.Panel_Close;

    public string MenuOpenName => Strings.Menu_Open;

    public string MenuCloseName => Strings.Menu_Close;

    public string ShareName => Strings.Menu_Share;

    public bool CanShare => _share is not null;

    public string ScanQrName => Strings.Menu_ScanQr;

    public bool CanScanQr => _scanner is not null && _session is not null;

    public string CheckLinkName => Strings.Menu_CheckLink;

    public bool CanCheckLink => _session is not null;

    public string ExternalLinksName => Strings.Menu_ExternalLinks;

    public bool HasExternalLinks => _externalLinks is not null;

    /// <summary>Whether links opened from other apps come to Ciron's detector (RF-QR-05). Off by default.</summary>
    public bool ExternalLinksEnabled
    {
        get => _externalLinks?.IsEnabled ?? false;
        set
        {
            if (_externalLinks is not null && _externalLinks.IsEnabled != value)
            {
                _externalLinks.IsEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The verdict being shown, or null (RF-QR-03).</summary>
    [ObservableProperty]
    public partial LinkCheckViewModel? LinkCheck { get; set; }

    public bool IsLinkCheckOpen => LinkCheck is not null;

    partial void OnLinkCheckChanged(LinkCheckViewModel? value)
    {
        OnPropertyChanged(nameof(IsLinkCheckOpen));
        OnPropertyChanged(nameof(IsPageVisible));
    }

    /// <summary>Analyzes a link or QR content locally and shows the verdict; nothing is requested (RF-QR-02, RF-QR-03).</summary>
    public void ShowLinkVerdict(string? content)
    {
        if (_session is null)
        {
            return;
        }

        IsMenuOpen = false;
        IsTabListOpen = false;
        IsNetworkOpen = false;
        IsShieldPanelOpen = false;
        LinkCheck = new LinkCheckViewModel(_session.AnalyzeLink(content));
    }

    /// <summary>Takes the link another app handed over, if any, to the detector (RF-QR-05).</summary>
    public void CheckPendingExternalLink()
    {
        if (_externalLinks?.TakePending() is { } link)
        {
            ShowLinkVerdict(link);
        }
    }

    /// <summary>Opens the camera scanner; the permission is asked for there, on first use (RF-QR-01, CU-02).</summary>
    [RelayCommand]
    private async Task ScanQrAsync()
    {
        IsMenuOpen = false;
        if (_scanner is null)
        {
            return;
        }

        var content = await _scanner.ScanAsync();
        if (content is not null)
        {
            ShowLinkVerdict(content);
        }
    }

    [RelayCommand]
    private void CheckTypedLink() => ShowLinkVerdict(AddressText);

    /// <summary>The user decided to open the analyzed link (RF-QR-03).</summary>
    [RelayCommand]
    private async Task OpenCheckedLinkAsync()
    {
        if (_session is null || LinkCheck is not { CanOpen: true } check)
        {
            return;
        }

        if (_session.Shield.Status != ShieldStatus.Active)
        {
            PageText = Strings.Link_ShieldNotReady;
            return;
        }

        LinkCheck = null;
        PageText = string.Empty;
        await _session.OpenLinkAsync(check.Verdict);
    }

    [RelayCommand]
    private void CancelLinkCheck() => LinkCheck = null;

    public ObservableCollection<TabItemViewModel> Tabs { get; } = [];

    [ObservableProperty]
    public partial bool CanRetryShield { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "Ciron";

    [ObservableProperty]
    public partial string AddressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ShieldText { get; set; } = Strings.Shield_Inactive;

    [ObservableProperty]
    public partial string PageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TabCountText { get; set; } = "0";

    [ObservableProperty]
    public partial string TabCountName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsTabListOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NavigateCommand), nameof(NewTabCommand), nameof(ReloadOrStopCommand))]
    public partial bool CanBrowse { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    public partial bool CanGoBack { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoForwardCommand))]
    public partial bool CanGoForward { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReopenTabCommand))]
    public partial bool CanReopenTab { get; set; }

    /// <summary>Native surface of the engine, or null where there is no engine yet (desktop, Fase 2).</summary>
    public IBrowserSurface? Surface { get; }

    public bool HasEngine => _session is not null && Surface is not null;

    /// <summary>The page is hidden while the tab list is open (a native view would cover it).</summary>
    public bool IsPageVisible => HasEngine && !IsTabListOpen && !IsNetworkOpen && !IsMenuOpen && !IsShieldPanelOpen && !IsLinkCheckOpen && !IsSettingsOpen && !IsFavoritesOpen && !IsHistoryOpen && !IsExtensionsOpen && !IsDownloadsOpen;

    public string NoEngineText => Strings.Desktop_NoEngine;

    public string AddressWatermark => Strings.Address_Watermark;

    public string GoText => Strings.Go;

    public string GoName => Strings.Go_Name;

    public string BackName => Strings.Back;

    public string ForwardName => Strings.Forward;

    public string ReloadOrStopName => IsLoading ? Strings.Stop : Strings.Reload;

    public string ReloadOrStopGlyph => IsLoading ? "✕" : "↻";

    public string RetryShieldName => Strings.Shield_Retry;

    public string NewTabName => Strings.Tab_New;

    public string ReopenTabName => Strings.Tab_Reopen;

    public string TabsDoneName => Strings.Tabs_Done;

    /// <summary>Connects the Shield and opens the first tab. Runs once, on the UI thread.</summary>
    public async Task StartAsync()
    {
        if (_session is null || _started)
        {
            return;
        }

        _started = true;
        CheckPendingExternalLink(); // A link that launched Ciron is analyzed while the Shield connects.
        var connecting = TickWhileConnectingAsync();
        try
        {
            await _session.StartAsync(BuildHome);
        }
        catch (Exception)
        {
            // Never leave the indicator spinning: an unexpected start-up error is shown as a failure.
            _startFailed = true;
            PageText = Strings.Start_Failed;
        }

        await connecting;
    }

    /// <summary>Reconnects a blocked Shield; only the user starts it (RF-ESC-03).</summary>
    [RelayCommand]
    private async Task RetryShieldAsync()
    {
        if (_session is null || !CanRetryShield)
        {
            return;
        }

        _startFailed = false;
        PageText = string.Empty;
        var retry = _session.RetryShieldAsync(); // The Shield is Connecting from here on.
        var connecting = TickWhileConnectingAsync();
        try
        {
            await retry;
        }
        catch (Exception)
        {
            _startFailed = true;
            PageText = Strings.Start_Failed;
        }

        await connecting;
    }

    /// <summary>Android back button or gesture: closes the tab list, or goes back in the page.</summary>
    public bool HandleBack()
    {
        if (IsLinkCheckOpen)
        {
            LinkCheck = null;
            return true;
        }

        if (IsSettingsOpen || IsFavoritesOpen || IsHistoryOpen || IsExtensionsOpen)
        {
            IsExtensionsOpen = false;
            IsSettingsOpen = false;
            IsFavoritesOpen = false;
            IsHistoryOpen = false;
            IsEraseConfirmOpen = false;
            return true;
        }

        if (IsShieldPanelOpen)
        {
            IsShieldPanelOpen = false;
            return true;
        }

        if (IsMenuOpen)
        {
            IsMenuOpen = false;
            return true;
        }

        if (IsNetworkOpen)
        {
            IsNetworkOpen = false;
            return true;
        }

        if (IsTabListOpen)
        {
            IsTabListOpen = false;
            return true;
        }

        if (CanGoBack)
        {
            GoBackCommand.Execute(null);
            return true;
        }

        return false;
    }

    partial void OnAddressTextChanged(string value) => _editingAddress = true;

    partial void OnIsTabListOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    partial void OnIsNetworkOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    partial void OnIsMenuOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    partial void OnIsShieldPanelOpenChanged(bool value) => OnPropertyChanged(nameof(IsPageVisible));

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(ReloadOrStopName));
        OnPropertyChanged(nameof(ReloadOrStopGlyph));
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task NavigateAsync()
    {
        if (_session is null)
        {
            return;
        }

        var typed = AddressText.Trim();
        var text = string.Equals(typed, FingerprintShortcut, StringComparison.OrdinalIgnoreCase) ? FingerprintAddress
            : string.Equals(typed, WebRtcShortcut, StringComparison.OrdinalIgnoreCase) ? WebRtcAddress
            : string.Equals(typed, PersistenceShortcut, StringComparison.OrdinalIgnoreCase) ? PersistenceAddress
            : string.Equals(typed, TrackersShortcut, StringComparison.OrdinalIgnoreCase) ? TrackersAddress
            : AddressText;
        if (_session.Tabs.Active is null)
        {
            await _session.OpenTabAsync();
        }

        _editingAddress = false;
        PageText = await _session.NavigateAsync(text) == AddressKind.Invalid ? Strings.Address_Invalid : string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task GoBackAsync() => _session?.GoBackAsync() ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private Task GoForwardAsync() => _session?.GoForwardAsync() ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private Task ReloadOrStopAsync()
        => _session is null ? Task.CompletedTask : IsLoading ? _session.StopAsync() : _session.ReloadAsync();

    [RelayCommand]
    private void ToggleShieldPanel()
    {
        if (ShieldPanel is null)
        {
            return;
        }

        IsNetworkOpen = false;
        IsTabListOpen = false;
        IsMenuOpen = false;
        IsShieldPanelOpen = !IsShieldPanelOpen;
        if (IsShieldPanelOpen)
        {
            ShieldPanel.Refresh();
        }
    }

    [RelayCommand]
    private void ToggleMenu()
    {
        IsShieldPanelOpen = false;
        IsNetworkOpen = false;
        IsTabListOpen = false;
        IsMenuOpen = !IsMenuOpen;
        if (IsMenuOpen)
        {
            _ = RefreshExtensionActionsAsync();
        }
    }

    /// <summary>Shares the address of the page without tracking parameters (RF-NAV-06).</summary>
    [RelayCommand]
    private async Task ShareAsync()
    {
        IsMenuOpen = false;
        if (_share is null || _session?.GetShareableUri() is not { } uri)
        {
            PageText = Strings.Share_Nothing;
            return;
        }

        await _share.ShareTextAsync(uri.AbsoluteUri);
    }

    [RelayCommand]
    private void ToggleTabList()
    {
        IsShieldPanelOpen = false;
        IsMenuOpen = false;
        IsNetworkOpen = false;
        IsTabListOpen = !IsTabListOpen;
    }

    [RelayCommand]
    private void ToggleNetwork()
    {
        if (_session?.NetworkSettings is not { } current || Network is null)
        {
            return;
        }

        IsTabListOpen = false;
        IsMenuOpen = false;
        IsShieldPanelOpen = false;
        IsNetworkOpen = !IsNetworkOpen;
        if (IsNetworkOpen)
        {
            Network.Load(current);
        }
    }

    // Closes the tabs, applies the network the user chose and reconnects the Shield (CU-07).
    private async Task ApplyNetworkAsync(ShieldNetworkSettings settings)
    {
        if (_session is null)
        {
            return;
        }

        IsNetworkOpen = false;
        _startFailed = false;
        PageText = string.Empty;
        var change = _session.ChangeNetworkAsync(settings);
        var connecting = TickWhileConnectingAsync();
        try
        {
            await change;
        }
        catch (Exception)
        {
            _startFailed = true;
            PageText = Strings.Start_Failed;
        }

        await connecting;
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task NewTabAsync()
    {
        if (_session is not null && await _session.OpenHomeTabAsync() is not null)
        {
            IsTabListOpen = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanReopenTab))]
    private async Task ReopenTabAsync()
    {
        if (_session is not null && await _session.ReopenClosedTabAsync() is not null)
        {
            IsTabListOpen = false;
        }
    }

    [RelayCommand]
    private void SelectTab(TabItemViewModel? item)
    {
        if (item is not null)
        {
            _session?.Tabs.Activate(item.Tab);
            IsTabListOpen = false;
        }
    }

    [RelayCommand]
    private Task CloseTabAsync(TabItemViewModel? item)
        => item is null || _session is null ? Task.CompletedTask : _session.Tabs.CloseAsync(item.Tab);

    private void RefreshTabs()
    {
        if (_session is null)
        {
            return;
        }

        var tabs = _session.Tabs;
        Tabs.Clear();
        foreach (var tab in tabs.Tabs)
        {
            Tabs.Add(new TabItemViewModel(tab, ReferenceEquals(tab, tabs.Active)));
        }

        TabCountText = tabs.Tabs.Count.ToString(CultureInfo.CurrentCulture);
        TabCountName = string.Format(CultureInfo.CurrentCulture, Strings.Tabs_Count, tabs.Tabs.Count);
        CanReopenTab = tabs.CanReopenClosed && CanBrowse;

        var active = tabs.Active;
        CanGoBack = active?.Engine.CanGoBack ?? false;
        CanGoForward = active?.Engine.CanGoForward ?? false;
        IsLoading = active?.IsLoading ?? false;
        if (!_editingAddress)
        {
            AddressText = active?.Uri is { } shown && !StartPage.IsStartPage(shown) ? shown.ToString() : string.Empty;
            _editingAddress = false;
        }
    }

    // RNF-REN-02: visible progress at least once per second while the Shield connects.
    private async Task TickWhileConnectingAsync()
    {
        var seconds = 0;
        while (!_startFailed && _session?.Shield.Status is ShieldStatus.Inactive or ShieldStatus.Connecting)
        {
            UpdateShieldText(seconds);
            await Task.Delay(TimeSpan.FromSeconds(1));
            seconds++;
        }

        UpdateShieldText();
    }

    private void UpdateShieldText() => UpdateShieldText(0);

    private void UpdateShieldText(int seconds)
    {
        var shield = _session?.Shield;
        CanBrowse = shield?.Status == ShieldStatus.Active;
        CanRetryShield = shield?.Status == ShieldStatus.Blocked;
        CanReopenTab = CanBrowse && (_session?.Tabs.CanReopenClosed ?? false);
        var level = _session?.NetworkSettings?.Level ?? ShieldLevel.Maximum;
        var siteRelaxed = _session?.SiteShield.IsRelaxed(_session.Tabs.Active?.Uri?.IdnHost) == true;
        var reduced = shield?.Status == ShieldStatus.Active && (level == ShieldLevel.Reduced || siteRelaxed);

        // State flags for the badge tint. The glyph and text still carry the state (RI-UI-03);
        // the colour only reinforces it, never replaces it.
        ShieldIsActive = shield?.Status == ShieldStatus.Active;
        ShieldIsBlocked = shield?.Status == ShieldStatus.Blocked;
        ShieldIsBusy = shield?.Status is ShieldStatus.Inactive or ShieldStatus.Connecting or null;

        // Three shapes plus "blocked": never colour alone (RI-UI-03).
        ShieldGlyph = shield?.Status switch
        {
            ShieldStatus.Connecting => "◌",
            ShieldStatus.Active => reduced ? "◐" : "●",
            ShieldStatus.Blocked => "✕",
            _ => "○",
        };
        ShieldText = shield?.Status switch
        {
            ShieldStatus.Connecting => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Connecting, shield.NetworkName, seconds),
            ShieldStatus.Active when level == ShieldLevel.Reduced => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Reduced, shield.NetworkName),
            ShieldStatus.Active when siteRelaxed => Strings.Shield_Reduced_Site,
            ShieldStatus.Active => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Active, shield.NetworkName, shield.TimeToActive?.TotalSeconds ?? 0),
            ShieldStatus.Blocked => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Blocked, shield.BlockReason),
            _ => Strings.Shield_Inactive,
        };
        if (HasDeveloperWarning)
        {
            ShieldText = $"{ShieldText} · {DeveloperWarning}"; // RF-EXT-10: permanent while it is on.
        }

        ShieldIndicatorName = string.Format(CultureInfo.CurrentCulture, Strings.Shield_Indicator_Name, ShieldText);
        OnPropertyChanged(nameof(DeveloperWarning));
        OnPropertyChanged(nameof(HasDeveloperWarning));
    }
}
