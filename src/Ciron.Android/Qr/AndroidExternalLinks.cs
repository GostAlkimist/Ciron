using Android.Content;
using Android.Content.PM;
using Ciron.UI.Platform;

namespace Ciron.Android.Qr;

/// <summary>
/// Turns <see cref="LinkReceiverActivity"/> on and off (RF-QR-05) and keeps the last link received
/// in memory until the detector takes it. The switch is Android's own component state: Ciron
/// stores nothing for it.
/// </summary>
internal sealed class AndroidExternalLinks(Context context) : IExternalLinks
{
    private static readonly object Gate = new();
    private static string? _pending;

    private static event EventHandler? Received;

    public event EventHandler? LinkReceived
    {
        add => Received += value;
        remove => Received -= value;
    }

    public bool IsEnabled
    {
        get => context.PackageManager?.GetComponentEnabledSetting(Component) == ComponentEnabledState.Enabled;
        set => context.PackageManager?.SetComponentEnabledSetting(
            Component,
            value ? ComponentEnabledState.Enabled : ComponentEnabledState.Disabled,
            ComponentEnableOption.DontKillApp);
    }

    private ComponentName Component => new(context, Java.Lang.Class.FromType(typeof(LinkReceiverActivity)));

    public string? TakePending()
    {
        lock (Gate)
        {
            var link = _pending;
            _pending = null;
            return link;
        }
    }

    internal static void Receive(string link)
    {
        lock (Gate)
        {
            _pending = link;
        }

        Received?.Invoke(null, EventArgs.Empty);
    }
}
