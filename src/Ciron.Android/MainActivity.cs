using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using Avalonia.Android;
using Ciron.Core;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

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

        // Beta safety net: a bug in a single button or command must not close the whole app.
        // Catch an unhandled managed exception, keep Ciron alive, and show the error on screen so
        // it can be reported and fixed at the source. This is diagnostics for the beta, not a
        // replacement for the real fix.
        AndroidEnvironment.UnhandledExceptionRaiser += OnUnhandledManagedException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnUnhandledManagedException(object? sender, RaiseThrowableEventArgs e)
    {
        e.Handled = true; // Do not let it reach the default handler, which would crash the process.
        ShowError(e.Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        ShowError(e.Exception);
    }

    private void ShowError(Exception ex)
    {
        // Exception type + the throwing method is usually enough to locate the bug and avoids
        // leaking page URLs that a message might carry (CLAUDE.md: no URLs in release output).
        var where = new System.Diagnostics.StackTrace(ex, fNeedFileInfo: false).GetFrame(0)?.GetMethod();
        var at = where is null ? string.Empty : $" @ {where.DeclaringType?.Name}.{where.Name}";
        var text = $"Ciron: {ex.GetType().Name}{at}";
        try
        {
            RunOnUiThread(() => Toast.MakeText(this, text, ToastLength.Long)?.Show());
        }
        catch
        {
            // Best effort; never throw from the handler.
        }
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
