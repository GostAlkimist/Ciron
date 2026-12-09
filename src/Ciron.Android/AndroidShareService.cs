using Android.Content;
using Ciron.UI.Platform;

namespace Ciron.Android;

/// <summary>
/// Android share sheet (RF-NAV-06). Only the text Ciron hands over is shared: an address already
/// cleaned of tracking parameters. No title, no referrer, no extras.
/// </summary>
internal sealed class AndroidShareService(Context context) : IShareService
{
    public Task ShareTextAsync(string text)
    {
        var send = new Intent(Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(Intent.ExtraText, text);
        var chooser = Intent.CreateChooser(send, (string?)null)!;
        chooser.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(chooser);
        return Task.CompletedTask;
    }
}
