using Android.Content;
using AndroidUri = Android.Net.Uri;
using Ciron.UI.Platform;

namespace Ciron.Android.Platform;

/// <summary>
/// Opens a downloaded file or a web address with another app, on the user's action (RF-NAV-08,
/// RF-ACT-02). A download is shared through a private FileProvider with a read-only, per-open grant;
/// nothing leaves the device on its own.
/// </summary>
internal sealed class AndroidExternalOpener(global::Android.Content.Context context) : IExternalOpener
{
    private const string Authority = "com.arcasoft.ciron.fileprovider";

    public void OpenDownload(string path, string? mimeType)
    {
        try
        {
            var file = new Java.IO.File(path);
            var uri = global::AndroidX.Core.Content.FileProvider.GetUriForFile(context, Authority, file);
            using var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, string.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (Java.Lang.Exception)
        {
            // No app can open it: nothing happens. Ciron never installs anything itself.
        }
    }

    public void OpenExternal(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            return;
        }

        try
        {
            using var intent = new Intent(Intent.ActionView, AndroidUri.Parse(uri.AbsoluteUri));
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (Java.Lang.Exception)
        {
        }
    }
}
