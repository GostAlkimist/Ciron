using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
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
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Privacy screen: FLAG_SECURE hides the browsing content when Ciron is not in the
        // foreground (the app-switcher/Recents preview is blanked) and blocks screenshots and
        // screen recording. Consistent with Ciron's always-private design; no page is exposed
        // when the user leaves the app.
        //
        // It MUST be set before base.OnCreate (before Avalonia creates the content surface):
        // adding it afterwards forces the live surface to be re-created, which can stall the main
        // thread on a cold start and show the "Ciron no responde" (ANR) dialog.
        Window?.AddFlags(WindowManagerFlags.Secure);

        base.OnCreate(savedInstanceState);
    }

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
