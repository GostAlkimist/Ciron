using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using AndroidX.WebKit;
using Avalonia.Android;
using Avalonia.Platform;
using Avalonia.Threading;
using Ciron.Engine;
using Ciron.UI.Platform;
using AWebView = Android.Webkit.WebView;
using ConsoleMessageEventArgs = Ciron.Engine.ConsoleMessageEventArgs;
using NavigationCompletedEventArgs = Ciron.Engine.NavigationCompletedEventArgs;
using RequestStartingEventArgs = Ciron.Engine.RequestStartingEventArgs;

namespace Ciron.Android.Engine;

/// <summary>
/// IBrowserEngine over android.webkit.WebView plus AndroidX WebKit ("plan B" of SUP-01, see
/// docs/fase0/P0.2-informe.md). The UI only receives an opaque native handle (RES-02).
/// </summary>
public sealed class AndroidWebViewEngine : IBrowserEngine, IBrowserSurface
{
    /// <summary>Origin for pages bundled in the APK (test pages such as fingerprint.html, P0.4).</summary>
    public const string AppAssetsOrigin = "https://appassets.androidplatform.net";

    private const string LogTag = "Ciron";

    private readonly List<string> _scripts = [];
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private AWebView? _webView;
    private FrameLayout? _container;
    private WebViewAssetLoader? _assetLoader;
    private string? _userAgent;

    public bool IsInitialized => _webView is not null;

    public event EventHandler<RequestStartingEventArgs>? RequestStarting;

    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler<ConsoleMessageEventArgs>? ConsoleMessage;

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _ready.Task.WaitAsync(cancellationToken);

    public async Task NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        await InitializeAsync(cancellationToken);
        await Dispatcher.UIThread.InvokeAsync(() => _webView!.LoadUrl(uri.AbsoluteUri));
    }

    public void AddDocumentStartScript(string script)
    {
        ArgumentException.ThrowIfNullOrEmpty(script);
        Dispatcher.UIThread.VerifyAccess();
        EnsureDocumentStartSupported();

        _scripts.Add(script);
        if (_webView is not null)
        {
            ApplyDocumentStartScript(_webView, script);
        }
    }

    public void SetUserAgent(string userAgent)
    {
        ArgumentException.ThrowIfNullOrEmpty(userAgent);
        Dispatcher.UIThread.VerifyAccess();

        _userAgent = userAgent;
        if (_webView?.Settings is { } settings)
        {
            settings.UserAgentString = userAgent;
        }
    }

    public async Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        var cookiesCleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (CookieManager.Instance is { } cookies)
            {
                cookies.RemoveAllCookies(new BoolCallback(_ => cookiesCleared.TrySetResult()));
                cookies.Flush();
            }
            else
            {
                cookiesCleared.TrySetResult();
            }

            WebStorage.Instance?.DeleteAllData();
            _webView?.ClearCache(true);
            _webView?.ClearHistory();
            _webView?.ClearFormData();
        });
        await cookiesCleared.Task.WaitAsync(cancellationToken);
    }

    public IPlatformHandle Attach(IPlatformHandle parent)
    {
        var context = (parent as AndroidViewControlHandle)?.View.Context ?? global::Android.App.Application.Context;
        var webView = _webView ?? CreateWebView(context);

        // The WebView lives in a throw-away container: Avalonia disposes the container when it
        // destroys the handle, while the WebView (and its page) survives re-attachment.
        (webView.Parent as ViewGroup)?.RemoveView(webView); // A second Attach can arrive before Detach.
        _container = new FrameLayout(context);
        _container.AddView(webView, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _ready.TrySetResult();
        return new AndroidViewControlHandle(_container);
    }

    public void Detach(IPlatformHandle handle)
    {
        // Only the container that is being destroyed releases the WebView (a late Detach must not
        // pull it out of a newer container).
        if (handle is not AndroidViewControlHandle { View: ViewGroup container })
        {
            return;
        }

        if (_webView?.Parent is ViewGroup parent && JNIEnv.IsSameObject(parent.Handle, container.Handle))
        {
            container.RemoveView(_webView);
        }

        if (_container is not null && JNIEnv.IsSameObject(_container.Handle, container.Handle))
        {
            _container = null;
        }
    }

    private AWebView CreateWebView(Context context)
    {
        var webView = new AWebView(context);
        var settings = webView.Settings!;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.AllowFileAccess = false;   // No file:// access from pages.
        settings.AllowContentAccess = false;
        settings.SetGeolocationEnabled(false); // RF-ESC-14: denied by default.
        settings.MediaPlaybackRequiresUserGesture = true;
        settings.SetSupportMultipleWindows(false);
        if (_userAgent is not null)
        {
            settings.UserAgentString = _userAgent;
        }

        CookieManager.Instance?.SetAcceptThirdPartyCookies(webView, false); // RF-ESC-13

        // RF-ESC-11: never send the app package in X-Requested-With. AndroidX marks this API as
        // deprecated because new WebViews no longer send the header; older ones still do.
#pragma warning disable CS0618
        if (WebViewFeature.IsFeatureSupported(WebViewFeature.RequestedWithHeaderAllowList))
        {
            WebSettingsCompat.SetRequestedWithHeaderOriginAllowList(settings, new List<string>());
        }
#pragma warning restore CS0618

        // Page fields are not handed to the system autofill service (RES-03).
        webView.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;

        _assetLoader = new WebViewAssetLoader.Builder()
            .AddPathHandler("/assets/", new WebViewAssetLoader.AssetsPathHandler(context))!
            .Build();

        webView.SetWebViewClient(new EngineClient(this));
        webView.SetWebChromeClient(new EngineChromeClient(this));

        foreach (var script in _scripts)
        {
            ApplyDocumentStartScript(webView, script);
        }

        _webView = webView;
        return webView;
    }

    private static void EnsureDocumentStartSupported()
    {
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript))
        {
            throw new NotSupportedException("This Android System WebView cannot inject scripts at document start.");
        }
    }

    private static void ApplyDocumentStartScript(AWebView webView, string script)
    {
        // RF-ESC-08: runs before any site script, in every frame whose origin matches "*".
        _ = WebViewCompat.AddDocumentStartJavaScript(webView, script, new List<string> { "*" });
    }

    private WebResourceResponse? OnInterceptRequest(IWebResourceRequest request)
    {
        var url = request.Url?.ToString();
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return Blocked();
        }

        var args = new RequestStartingEventArgs(uri, request.IsForMainFrame, request.Method ?? "GET");
        RequestStarting?.Invoke(this, args);
        if (args.Block)
        {
            return Blocked();
        }

        // Bundled test pages never touch the network.
        return url.StartsWith(AppAssetsOrigin + "/", StringComparison.Ordinal)
            ? _assetLoader?.ShouldInterceptRequest(request.Url!) ?? Blocked()
            : null;
    }

    private static WebResourceResponse Blocked()
        => new("text/plain", "utf-8", 403, "Blocked by Ciron", new Dictionary<string, string>(), new MemoryStream(Array.Empty<byte>()));

    private void OnPageFinished(string? url, bool success, string? error)
    {
        Uri.TryCreate(url, UriKind.Absolute, out var uri);
        NavigationCompleted?.Invoke(this, new NavigationCompletedEventArgs(uri, success, error));
    }

    private void OnConsole(string message)
    {
        // Only Ciron's own fixed marker reaches logcat; page messages never do (no page data in logs).
        if (message == DiagnosticScripts.ProbeMarker)
        {
            Log.Info(LogTag, message);
        }

        ConsoleMessage?.Invoke(this, new ConsoleMessageEventArgs(message));
    }

    private sealed class EngineClient(AndroidWebViewEngine owner) : WebViewClient
    {
        private bool _mainFrameFailed;

        public override WebResourceResponse? ShouldInterceptRequest(AWebView? view, IWebResourceRequest? request)
            => request is null ? null : owner.OnInterceptRequest(request);

        public override bool ShouldOverrideUrlLoading(AWebView? view, IWebResourceRequest? request)
        {
            // Only web pages load inside Ciron; intent:, market:, tel: and other schemes are refused.
            var scheme = request?.Url?.Scheme;
            return scheme is not ("https" or "http");
        }

        public override void OnPageStarted(AWebView? view, string? url, Bitmap? favicon)
        {
            _mainFrameFailed = false;
            base.OnPageStarted(view, url, favicon);
        }

        public override void OnReceivedError(AWebView? view, IWebResourceRequest? request, WebResourceError? error)
        {
            base.OnReceivedError(view, request, error);
            if (request?.IsForMainFrame == true)
            {
                _mainFrameFailed = true;
                owner.OnPageFinished(request.Url?.ToString(), false, error?.Description?.ToString());
            }
        }

        public override void OnPageFinished(AWebView? view, string? url)
        {
            base.OnPageFinished(view, url);
            if (!_mainFrameFailed)
            {
                owner.OnPageFinished(url, true, null);
            }
        }
    }

    private sealed class EngineChromeClient(AndroidWebViewEngine owner) : WebChromeClient
    {
        public override bool OnConsoleMessage(global::Android.Webkit.ConsoleMessage? consoleMessage)
        {
            owner.OnConsole(consoleMessage?.Message() ?? string.Empty);
            return true; // Handled: keeps page console output out of logcat.
        }

        // RF-ESC-14: location, camera and microphone are refused without a dialog.
        public override void OnGeolocationPermissionsShowPrompt(string? origin, GeolocationPermissions.ICallback? callback)
            => callback?.Invoke(origin, false, false);

        public override void OnPermissionRequest(PermissionRequest? request) => request?.Deny();
    }

    private sealed class BoolCallback(Action<bool> action) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value)
            => action(value is Java.Lang.Boolean b && b.BooleanValue());
    }
}
