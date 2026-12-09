using Android.Webkit;
using AndroidX.WebKit;
using Avalonia.Threading;
using Ciron.Engine;

namespace Ciron.Android.Engine;

/// <summary>
/// Creates one <see cref="AndroidWebViewEngine"/> per tab, each in its own WebView profile
/// (AndroidX WebKit MULTI_PROFILE), so tabs never share cookies, cache or storage (RF-PES-02).
/// </summary>
public sealed class AndroidEngineFactory : IBrowserEngineFactory
{
    public string? IsolationUnavailableReason
        => WebViewFeature.IsFeatureSupported(WebViewFeature.MultiProfile)
            ? null
            : "Actualiza Android System WebView desde Google Play: esta versión no permite aislar las pestañas.";

    public IBrowserEngine Create(string containerId) => new AndroidWebViewEngine(containerId);

    public async Task DeleteAllDataAsync(CancellationToken cancellationToken = default)
    {
        var cookiesCleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // Containers left by a session that Android killed.
            if (WebViewFeature.IsFeatureSupported(WebViewFeature.MultiProfile) && IProfileStore.Instance is { } store)
            {
                foreach (var name in (store.AllProfileNames ?? []).ToList())
                {
                    if (name == "Default")
                    {
                        continue; // The default profile cannot be deleted; it is emptied below.
                    }

                    try
                    {
                        store.DeleteProfile(name);
                    }
                    catch (Java.Lang.IllegalStateException)
                    {
                        // In use by a live WebView of this session.
                    }
                }
            }

            WebStorage.Instance?.DeleteAllData();
            if (CookieManager.Instance is { } cookies)
            {
                cookies.RemoveAllCookies(new ClearedCallback(cookiesCleared));
                cookies.Flush();
            }
            else
            {
                cookiesCleared.TrySetResult();
            }
        });
        await cookiesCleared.Task.WaitAsync(cancellationToken);
    }

    private sealed class ClearedCallback(TaskCompletionSource done) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => done.TrySetResult();
    }
}
