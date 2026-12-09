using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ciron.Shield.Network;
using Ciron.UI.Resources;

namespace Ciron.UI.ViewModels;

/// <summary>
/// Settings of the Shield's network layer: level and own proxy with a connection test
/// (CU-07, RF-ESC-04). It never applies anything by itself: the user presses Apply, and the
/// Reduced level also needs an explicit confirmation (RF-ESC-19: the level never drops on its own).
/// </summary>
public sealed partial class NetworkSettingsViewModel : ViewModelBase
{
    private readonly Func<ProxySettings, Task<ProxyTestResult>> _test;
    private readonly Func<ShieldNetworkSettings, Task> _apply;

    public NetworkSettingsViewModel(
        ShieldNetworkSettings current,
        Func<ProxySettings, Task<ProxyTestResult>> test,
        Func<ShieldNetworkSettings, Task> apply)
    {
        _test = test;
        _apply = apply;
        Load(current);
    }

    [ObservableProperty]
    public partial bool IsMaximum { get; set; }

    [ObservableProperty]
    public partial bool IsStandard { get; set; }

    [ObservableProperty]
    public partial bool IsReduced { get; set; }

    [ObservableProperty]
    public partial bool IsSocks5 { get; set; } = true;

    [ObservableProperty]
    public partial bool IsHttp { get; set; }

    [ObservableProperty]
    public partial string Host { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Port { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UserName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ReducedConfirmed { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand), nameof(ApplyCommand))]
    public partial bool IsBusy { get; set; }

    public string TitleText => Strings.Net_Title;

    public string MaximumText => Strings.Net_Level_Maximum;

    public string MaximumHelp => Strings.Net_Level_Maximum_Help;

    public string StandardText => Strings.Net_Level_Standard;

    public string StandardHelp => Strings.Net_Level_Standard_Help;

    public string ReducedText => Strings.Net_Level_Reduced;

    public string ReducedHelp => Strings.Net_Level_Reduced_Help;

    public string ReducedConfirmText => Strings.Net_Reduced_Confirm;

    public string Socks5Text => Strings.Net_Proxy_Socks5;

    public string HttpText => Strings.Net_Proxy_Http;

    public string HostLabel => Strings.Net_Proxy_Host;

    public string PortLabel => Strings.Net_Proxy_Port;

    public string UserLabel => Strings.Net_Proxy_User;

    public string PasswordLabel => Strings.Net_Proxy_Password;

    public string TestText => Strings.Net_Test;

    public string ApplyText => Strings.Net_Apply;

    public string WarningText => Strings.Net_Change_Warning + " " + Strings.Net_Not_Saved;

    /// <summary>Shows the current settings. The stored password is never shown back.</summary>
    public void Load(ShieldNetworkSettings current)
    {
        IsMaximum = current.Level == ShieldLevel.Maximum;
        IsStandard = current.Level == ShieldLevel.Standard;
        IsReduced = current.Level == ShieldLevel.Reduced;
        ReducedConfirmed = false;
        StatusText = string.Empty;
        if (current.Proxy is { } proxy)
        {
            IsSocks5 = proxy.Kind == ProxyKind.Socks5;
            IsHttp = !IsSocks5;
            Host = proxy.Host;
            Port = proxy.Port.ToString(CultureInfo.InvariantCulture);
            UserName = proxy.UserName ?? string.Empty;
            Password = string.Empty;
        }
    }

    /// <summary>The proxy typed in the form, or null when host or port are not usable.</summary>
    public ProxySettings? BuildProxy()
    {
        if (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            return null;
        }

        var proxy = new ProxySettings(
            IsHttp ? ProxyKind.Http : ProxyKind.Socks5,
            Host.Trim(),
            port,
            string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim(),
            string.IsNullOrEmpty(Password) ? null : Password);
        return proxy.IsValid ? proxy : null;
    }

    private bool CanRun => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task TestAsync() => await RunTestAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ApplyAsync()
    {
        ShieldNetworkSettings settings;
        if (IsStandard)
        {
            // CU-07: the proxy is tested first and only applied when it works.
            if (await RunTestAsync() is not { } proxy)
            {
                return;
            }

            settings = new ShieldNetworkSettings(ShieldLevel.Standard, proxy);
        }
        else if (IsReduced)
        {
            if (!ReducedConfirmed)
            {
                StatusText = Strings.Net_Status_Confirm_Needed;
                return;
            }

            settings = new ShieldNetworkSettings(ShieldLevel.Reduced, BuildProxy());
        }
        else
        {
            settings = new ShieldNetworkSettings(ShieldLevel.Maximum, BuildProxy());
        }

        IsBusy = true;
        try
        {
            await _apply(settings);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<ProxySettings?> RunTestAsync()
    {
        if (BuildProxy() is not { } proxy)
        {
            StatusText = Strings.Net_Status_Invalid;
            return null;
        }

        IsBusy = true;
        StatusText = Strings.Net_Status_Testing;
        try
        {
            var result = await _test(proxy);
            StatusText = result.Succeeded
                ? Strings.Net_Status_Test_Ok
                : string.Format(CultureInfo.CurrentCulture, Strings.Net_Status_Test_Failed, result.Message);
            return result.Succeeded ? proxy : null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Texts follow the interface language at once (RF-PER-07).</summary>
    public void RefreshTexts() => OnPropertyChanged(string.Empty);
}
