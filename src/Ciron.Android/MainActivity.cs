using Android.App;
using Android.Content.PM;
using Avalonia.Android;
using Ciron.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Ciron.Android;

[Activity(
    Label = "Ciron",
    Theme = "@style/CironTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnDestroy()
    {
        // Closing Ciron (not a rotation): delete every tab container now (RF-PES-03). If Android
        // kills the process first, the same wipe runs at the next start.
        if (IsFinishing && Avalonia.Application.Current is Ciron.UI.App { Services: { } services })
        {
            _ = services.GetService<BrowserSession>()?.ShutdownAsync();
        }

        base.OnDestroy();
    }
}
