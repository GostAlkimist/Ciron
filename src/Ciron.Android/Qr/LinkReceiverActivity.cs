using Android.App;
using Android.Content;
using Android.OS;

namespace Ciron.Android.Qr;

/// <summary>
/// Receives web links opened from other apps (RF-QR-05). Disabled in the manifest: it only exists
/// for Android once the user turns the option on. It opens nothing: it hands the address to the
/// detector and shows Ciron, where the verdict appears before any request (RF-QR-03).
/// </summary>
[Activity(
    Label = "Ciron",
    Theme = "@android:style/Theme.NoDisplay",
    Enabled = false,
    Exported = true,
    NoHistory = true,
    ExcludeFromRecents = true)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataSchemes = ["http", "https"])]
public class LinkReceiverActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Only the address is read; extras, referrer and the calling app are ignored.
        var link = Intent?.DataString;
        if (!string.IsNullOrWhiteSpace(link))
        {
            AndroidExternalLinks.Receive(link);
            var main = new Intent(this, typeof(MainActivity));
            main.AddFlags(ActivityFlags.NewTask | ActivityFlags.ReorderToFront);
            StartActivity(main);
        }

        Finish();
    }
}
