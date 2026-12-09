using Android.Content;
using Ciron.UI.Platform;

namespace Ciron.Android.Qr;

/// <summary>Opens <see cref="QrScannerActivity"/> and waits for what it read (RF-QR-01).</summary>
internal sealed class AndroidQrScanner(Context context) : IQrScanner
{
    private static readonly object Gate = new();
    private static TaskCompletionSource<string?>? _pending;

    public Task<string?> ScanAsync()
    {
        TaskCompletionSource<string?> pending;
        lock (Gate)
        {
            _pending?.TrySetResult(null);
            pending = _pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        var intent = new Intent(context, typeof(QrScannerActivity));
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.NoHistory | ActivityFlags.ExcludeFromRecents);
        context.StartActivity(intent);
        return pending.Task;
    }

    /// <summary>Called by the scanner with the content read, or null when it closes without one.</summary>
    internal static void Deliver(string? content)
    {
        lock (Gate)
        {
            _pending?.TrySetResult(content);
            _pending = null;
        }
    }
}
