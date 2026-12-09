using Android.App;
using Android.Content.PM;
using Avalonia.Android;

namespace Ciron.Android;

[Activity(
    Label = "Ciron",
    Theme = "@style/CironTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
}
