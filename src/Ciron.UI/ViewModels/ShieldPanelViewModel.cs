using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ciron.Core;
using Ciron.Engine;
using Ciron.Shield.Network;
using Ciron.UI.Resources;

namespace Ciron.UI.ViewModels;

/// <summary>
/// The Shield summary opened from the indicator (CU-03, RF-ESC-18): level, what address sites
/// see, trackers blocked on the page, and the choices for the current site (RF-ESC-14, RF-ESC-19).
/// Plain language, no jargon (RNF-USA-04).
/// </summary>
public sealed partial class ShieldPanelViewModel : ViewModelBase
{
    private readonly BrowserSession _session;
    private Uri? _site;
    private bool _loading;

    public ShieldPanelViewModel(BrowserSession session)
    {
        _session = session;
    }

    [ObservableProperty]
    public partial string LevelText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TrackersText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VisibleIpText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SiteText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSite { get; set; }

    [ObservableProperty]
    public partial string FingerprintWarning { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFingerprintWarning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewIdentityCommand))]
    public partial bool IsRenewingIdentity { get; set; }

    [ObservableProperty]
    public partial bool BlockTrackersHere { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowLocation { get; set; }

    [ObservableProperty]
    public partial bool AllowCamera { get; set; }

    [ObservableProperty]
    public partial bool AllowMicrophone { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckIpCommand))]
    public partial bool IsCheckingIp { get; set; }

    public string TitleText => Strings.Panel_Title;

    public string CheckIpText => Strings.Panel_Ip_Check;

    public string BlockTrackersText => Strings.Panel_Site_BlockTrackers;

    public string BlockTrackersHelp => Strings.Panel_Site_BlockTrackers_Help;

    public string LocationText => Strings.Panel_Site_Location;

    public string CameraText => Strings.Panel_Site_Camera;

    public string MicrophoneText => Strings.Panel_Site_Microphone;

    public string PermissionsHelp => Strings.Panel_Site_Permissions_Help;

    /// <summary>Reads the current state. Called when the panel opens and when the page changes.</summary>
    public void Refresh()
    {
        _loading = true;
        try
        {
            var level = _session.NetworkSettings?.Level ?? ShieldLevel.Maximum;
            LevelText = string.Format(CultureInfo.CurrentCulture, Strings.Panel_Level, LevelName(level));
            RefreshTrackers();

            var uri = _session.Tabs.Active?.Uri;
            _site = uri is not null && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
            HasSite = _site is not null;
            SiteText = _site is null
                ? Strings.Panel_NoSite
                : string.Format(CultureInfo.CurrentCulture, Strings.Panel_Site, _site.Host);
            BlockTrackersHere = !_session.SiteShield.IsRelaxed(_site?.IdnHost);
            AllowLocation = _session.Permissions.IsGranted(_site, SitePermission.Location);
            AllowCamera = _session.Permissions.IsGranted(_site, SitePermission.Camera);
            AllowMicrophone = _session.Permissions.IsGranted(_site, SitePermission.Microphone);

            // RF-ESC-20: an active extension changing the page breaks the uniform fingerprint.
            var altering = _session.ActiveTabPageAlteringExtensions;
            HasFingerprintWarning = altering.Count > 0;
            FingerprintWarning = altering.Count == 0
                ? string.Empty
                : string.Format(CultureInfo.CurrentCulture, Strings.Panel_FingerprintWarning, string.Join(", ", altering));
        }
        finally
        {
            _loading = false;
        }
    }

    public void RefreshTrackers()
        => TrackersText = string.Format(CultureInfo.CurrentCulture, Strings.Panel_Trackers, _session.TrackersBlockedInActiveTab);

    public static string LevelName(ShieldLevel level) => level switch
    {
        ShieldLevel.Standard => Strings.Panel_Level_Standard,
        ShieldLevel.Reduced => Strings.Panel_Level_Reduced,
        _ => Strings.Panel_Level_Maximum,
    };

    partial void OnBlockTrackersHereChanged(bool value)
    {
        if (!_loading)
        {
            _session.SiteShield.SetRelaxed(_site, !value);
        }
    }

    partial void OnAllowLocationChanged(bool value) => SetPermission(SitePermission.Location, value);

    partial void OnAllowCameraChanged(bool value) => SetPermission(SitePermission.Camera, value);

    partial void OnAllowMicrophoneChanged(bool value) => SetPermission(SitePermission.Microphone, value);

    private void SetPermission(SitePermission permission, bool granted)
    {
        if (!_loading)
        {
            _session.Permissions.Set(_site, permission, granted);
        }
    }

    public string NewIdentityText => Strings.Panel_NewIdentity;

    public string NewIdentityHelp => Strings.Panel_NewIdentity_Help;

    private bool CanRenewIdentity => !IsRenewingIdentity;

    /// <summary>"Nueva identidad" (RF-ESC-07): closes tabs, clears containers and renews circuits.</summary>
    [RelayCommand(CanExecute = nameof(CanRenewIdentity))]
    private async Task NewIdentityAsync()
    {
        IsRenewingIdentity = true;
        try
        {
            await _session.NewIdentityAsync();
        }
        finally
        {
            IsRenewingIdentity = false;
        }
    }

    private bool CanCheckIp => !IsCheckingIp;

    /// <summary>Only on request: asks through the tunnel which address sites see.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckIp))]
    private async Task CheckIpAsync()
    {
        IsCheckingIp = true;
        VisibleIpText = Strings.Panel_Ip_Checking;
        try
        {
            var info = await _session.CheckVisibleIpAsync();
            if (info is null)
            {
                VisibleIpText = Strings.Panel_Ip_Failed;
                return;
            }

            var country = CountryName(info.CountryCode) is { } name
                ? string.Format(CultureInfo.CurrentCulture, Strings.Panel_Ip_Country, name)
                : Strings.Panel_Ip_Country_Unknown;
            VisibleIpText = string.Join(
                ' ',
                string.Format(CultureInfo.CurrentCulture, Strings.Panel_Ip_Result, info.Address),
                info.IsTor ? Strings.Panel_Ip_Tor : Strings.Panel_Ip_NotTor,
                country);
        }
        finally
        {
            IsCheckingIp = false;
        }
    }

    private static string? CountryName(string? code)
    {
        if (code is null)
        {
            return null;
        }

        try
        {
            return new RegionInfo(code).DisplayName;
        }
        catch (ArgumentException)
        {
            return code;
        }
    }

    /// <summary>Texts follow the interface language at once (RF-PER-07).</summary>
    public void RefreshTexts() => OnPropertyChanged(string.Empty);
}
