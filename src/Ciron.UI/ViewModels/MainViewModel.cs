using System.Globalization;
using Avalonia.Threading;
using Ciron.Core;
using Ciron.Shield;
using Ciron.UI.Platform;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

/// <summary>
/// Fase 0 browser screen: address bar, Shield indicator and the engine surface (P0.2, P0.3).
/// Talks to the engine only through <see cref="BrowserSession"/> (RES-02).
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    public const string HomeAddress = "https://check.torproject.org/";

    /// <summary>Shortcut for the bundled fingerprint test page (P0.4, PV-06/PV-07).</summary>
    public const string FingerprintShortcut = "huella";

    public const string FingerprintAddress = "https://appassets.androidplatform.net/assets/leak-pages/fingerprint.html";

    private readonly BrowserSession? _session;
    private bool _started;
    private bool _startFailed;

    public MainViewModel()
        : this(null, null)
    {
    }

    public MainViewModel(BrowserSession? session, IBrowserSurface? surface)
    {
        _session = session;
        Surface = surface;

        if (_session is not null)
        {
            _session.Shield.StatusChanged += (_, _) => Dispatcher.UIThread.Post(UpdateShieldText);
            _session.ProbeReceived += (_, _) => Dispatcher.UIThread.Post(() => ProbeText = Strings.Probe_Ok);
            _session.NavigationCompleted += (_, e) => Dispatcher.UIThread.Post(() =>
            {
                PageText = e.IsSuccess ? Strings.Nav_Loaded : string.Format(CultureInfo.CurrentCulture, Strings.Nav_Failed, e.Error);
                if (e.Uri is not null)
                {
                    AddressText = e.Uri.ToString();
                }
            });
        }

        UpdateShieldText();
    }

    [ObservableProperty]
    public partial string Title { get; set; } = "Ciron";

    [ObservableProperty]
    public partial string AddressText { get; set; } = HomeAddress;

    [ObservableProperty]
    public partial string ShieldText { get; set; } = Strings.Shield_Inactive;

    [ObservableProperty]
    public partial string ProbeText { get; set; } = Strings.Probe_Pending;

    [ObservableProperty]
    public partial string PageText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NavigateCommand))]
    public partial bool CanBrowse { get; set; }

    /// <summary>Native surface of the engine, or null where there is no engine yet (desktop, Fase 2).</summary>
    public IBrowserSurface? Surface { get; }

    public bool HasEngine => _session is not null && Surface is not null;

    public string NoEngineText => Strings.Desktop_NoEngine;

    public string AddressWatermark => Strings.Address_Watermark;

    public string GoText => Strings.Go;

    public string GoName => Strings.Go_Name;

    /// <summary>Connects the Shield and opens the home page. Runs once, on the UI thread.</summary>
    public async Task StartAsync()
    {
        if (_session is null || _started)
        {
            return;
        }

        _started = true;
        var connecting = TickWhileConnectingAsync();
        try
        {
            await _session.StartAsync(new Uri(HomeAddress));
        }
        catch (Exception)
        {
            // Never leave the indicator spinning: an unexpected start-up error is shown as a failure.
            _startFailed = true;
            PageText = Strings.Start_Failed;
        }

        await connecting;
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task NavigateAsync()
    {
        if (_session is null)
        {
            return;
        }

        var address = string.Equals(AddressText.Trim(), FingerprintShortcut, StringComparison.OrdinalIgnoreCase)
            ? FingerprintAddress
            : AddressText;
        if (!await _session.NavigateAsync(address))
        {
            PageText = Strings.Address_Invalid;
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
        ShieldText = shield?.Status switch
        {
            ShieldStatus.Connecting => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Connecting, shield.NetworkName, seconds),
            ShieldStatus.Active => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Active, shield.NetworkName, shield.TimeToActive?.TotalSeconds ?? 0),
            ShieldStatus.Blocked => string.Format(CultureInfo.CurrentCulture, Strings.Shield_Blocked, shield.BlockReason),
            _ => Strings.Shield_Inactive,
        };
    }
}
