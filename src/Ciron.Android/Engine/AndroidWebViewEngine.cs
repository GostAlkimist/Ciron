using Android.Content;
using Android.Graphics;
using Android.Net.Http;
using Android.Views;
using Android.Webkit;
using AndroidX.WebKit;
using Avalonia.Threading;
using Ciron.Engine;
using AWebView = Android.Webkit.WebView;
using ConsoleMessageEventArgs = Ciron.Engine.ConsoleMessageEventArgs;
using NavigationCompletedEventArgs = Ciron.Engine.NavigationCompletedEventArgs;
using EngineWebMessage = Ciron.Engine.WebMessage;
using RequestStartingEventArgs = Ciron.Engine.RequestStartingEventArgs;

namespace Ciron.Android.Engine;

/// <summary>
/// IBrowserEngine over android.webkit.WebView plus AndroidX WebKit ("plan B" of SUP-01, see
/// docs/fase0/decision-fase0.md). One engine per tab, each in its own WebView profile, which keeps
/// cookies, cache and storage apart from every other tab (RF-PES-02). The WebView is created the
/// first time the tab is shown; the UI never sees it (RES-02).
/// </summary>
public sealed class AndroidWebViewEngine : IBrowserEngine
{
    /// <summary>Origin for pages bundled in the APK (test pages such as fingerprint.html, P0.4).</summary>
    public const string AppAssetsOrigin = "https://appassets.androidplatform.net";

    private readonly string _profileName;
    private readonly List<string> _scripts = [];
    private readonly List<IScriptHandler> _extensionHandlers = [];
    private IReadOnlyList<string> _extensionScripts = [];
    private string? _messageObject;
    private Func<EngineWebMessage, Task<string?>>? _messageHandler;
    private bool _messageListenerAdded;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private AWebView? _webView;
    private IProfile? _profile;
    private WebViewAssetLoader? _assetLoader;
    private string? _userAgent;
    private ClientHints? _clientHints;
    private IDictionary<string, string> _navigationHeaders = new Dictionary<string, string>();
    private Uri? _localPageFor;
    private bool _localPageStarting;
    private bool _darkening;
    private bool _disposed;

    public AndroidWebViewEngine(string profileName)
    {
        _profileName = profileName;
    }

    public bool IsInitialized => _webView is not null;

    public Uri? CurrentUri { get; private set; }

    public string? Title { get; private set; }

    public bool CanGoBack { get; private set; }

    public bool CanGoForward { get; private set; }

    public bool IsLoading { get; private set; }

    public event EventHandler<RequestStartingEventArgs>? RequestStarting;

    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler? StateChanged;

    public event EventHandler<ConsoleMessageEventArgs>? ConsoleMessage;

    public event EventHandler<PermissionRequestedEventArgs>? PermissionRequested;

    public event EventHandler<DownloadRequestedEventArgs>? DownloadRequested;

    public event EventHandler<int>? VerticalScrollChanged;

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _ready.Task.WaitAsync(cancellationToken);

    public async Task NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        await InitializeAsync(cancellationToken);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _localPageFor = null;
            _localPageStarting = false;
            _webView?.LoadUrl(uri.AbsoluteUri, _navigationHeaders);
        });
    }

    public Task GoBackAsync() => OnUiAsync(w =>
    {
        if (w.CanGoBack())
        {
            w.GoBack();
        }
    });

    public Task GoForwardAsync() => OnUiAsync(w =>
    {
        if (w.CanGoForward())
        {
            w.GoForward();
        }
    });

    public Task ReloadAsync() => OnUiAsync(w =>
    {
        // Reloading an error page retries the address that failed.
        if (_localPageFor is { } failed)
        {
            _localPageFor = null;
            w.LoadUrl(failed.AbsoluteUri, _navigationHeaders);
        }
        else
        {
            w.Reload();
        }
    });

    public Task StopAsync() => OnUiAsync(w => w.StopLoading());

    public void SetPageDarkening(bool enabled)
    {
        _darkening = enabled;
        _ = OnUiAsync(w => ApplyDarkening(w, enabled));
    }

    public async Task<string?> EvaluateScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(script);
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_webView is { } webView)
            {
                webView.EvaluateJavascript(script, new StringCallback(done));
            }
            else
            {
                done.TrySetResult(null);
            }
        });
        using var registration = cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
        var json = await done.Task;
        return json is null or "null" ? null : json;
    }

    public Task ShowLocalPageAsync(string html, Uri failedUri) => OnUiAsync(w =>
    {
        _localPageFor = failedUri;
        _localPageStarting = true;
        CurrentUri = failedUri;

        // historyUrl keeps the failed address in the session history; the data page itself
        // triggers no request (and its CSP forbids every load).
        w.LoadDataWithBaseURL("about:blank", html, "text/html", "utf-8", failedUri.AbsoluteUri);
    });

    public void AddDocumentStartScript(string script)
    {
        ArgumentException.ThrowIfNullOrEmpty(script);
        Dispatcher.UIThread.VerifyAccess();
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript))
        {
            throw new NotSupportedException("This Android System WebView cannot inject scripts at document start.");
        }

        _scripts.Add(script);
        if (_webView is not null)
        {
            ApplyDocumentStartScript(_webView, script);
            ApplyExtensionScripts(_webView); // Keeps extension scripts last.
        }
    }

    public void SetExtensionScripts(IReadOnlyList<string> scripts)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        _extensionScripts = [.. scripts];
        _ = OnUiAsync(ApplyExtensionScripts); // Before the view exists they are applied when it is created.
    }

    public void SetWebMessageHandler(string objectName, Func<EngineWebMessage, Task<string?>>? handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(objectName);
        _messageObject = objectName;
        _messageHandler = handler;
        _ = OnUiAsync(ApplyMessageListener);
    }

    // RF-EXT-05: extension scripts are registered after the uniform profile script and therefore
    // run after it. Replacing the set removes the previous handlers first.
    private void ApplyExtensionScripts(AWebView webView)
    {
        foreach (var handler in _extensionHandlers)
        {
            handler.Remove();
        }

        _extensionHandlers.Clear();
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript))
        {
            return; // Without document-start scripts the engine refuses to load pages at all.
        }

        foreach (var script in _extensionScripts)
        {
            if (WebViewCompat.AddDocumentStartJavaScript(webView, script, new List<string> { "*" }) is { } handler)
            {
                _extensionHandlers.Add(handler);
            }
        }
    }

    private void ApplyMessageListener(AWebView webView)
    {
        if (_messageListenerAdded || _messageObject is not { } name || !WebViewFeature.IsFeatureSupported(WebViewFeature.WebMessageListener))
        {
            return;
        }

        // The object exists in every page (the same for everyone); the extension runtime script
        // removes it from the page before any site script runs.
        WebViewCompat.AddWebMessageListener(webView, name, new List<string> { "*" }, new MessageListener(this));
        _messageListenerAdded = true;
    }

    private async void OnPageMessage(string? body, string? origin, bool isMainFrame, JavaScriptReplyProxy? reply)
    {
        try
        {
            if (_messageHandler is not { } handler)
            {
                return;
            }

            var answer = await handler(new EngineWebMessage(body, origin, isMainFrame));
            if (answer is not null && reply is not null && !_disposed)
            {
                await Dispatcher.UIThread.InvokeAsync(() => reply.PostMessage(answer));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Java.Lang.Exception or OperationCanceledException)
        {
            // The page is gone or the handler failed: there is nobody to answer.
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

    public void SetClientHints(ClientHints hints)
    {
        ArgumentNullException.ThrowIfNull(hints);
        Dispatcher.UIThread.VerifyAccess();

        _clientHints = hints;
        if (_webView?.Settings is { } settings)
        {
            ApplyClientHints(settings, hints);
        }
    }

    public void SetNavigationHeaders(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        _navigationHeaders = new Dictionary<string, string>(headers);
    }

    public async Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        var cookiesCleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_profile?.CookieManager is { } cookies)
            {
                cookies.RemoveAllCookies(new BoolCallback(_ => cookiesCleared.TrySetResult()));
                cookies.Flush();
            }
            else
            {
                cookiesCleared.TrySetResult();
            }

            _profile?.WebStorage?.DeleteAllData();
            _webView?.ClearCache(true);
            _webView?.ClearHistory();
            _webView?.ClearFormData();
        });
        await cookiesCleared.Task.WaitAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _ready.TrySetCanceled();
            if (_webView is { } webView)
            {
                _webView = null;
                (webView.Parent as ViewGroup)?.RemoveView(webView);
                webView.StopLoading();
                webView.Destroy();
                webView.Dispose();
            }

            // The container dies with the tab: its cookies, cache and storage are deleted (RF-PES-02).
            _profile = null;
            try
            {
                IProfileStore.Instance?.DeleteProfile(_profileName);
            }
            catch (Java.Lang.IllegalStateException)
            {
                // Still in use by a WebView that Android has not released yet; it is deleted at next start.
            }
        });
    }

    /// <summary>Called by the surface the first time the tab is shown. Returns the tab's native view.</summary>
    internal AWebView GetOrCreateView(Context context)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_webView is { } existing)
        {
            return existing;
        }

        // The WebView answers prefers-color-scheme from the theme of its context. A fixed light theme
        // keeps the system's dark mode from reaching sites (RF-ESC-08, RF-PER-06: the site reads "light").
        var webView = new AWebView(new ContextThemeWrapper(context, global::Android.Resource.Style.ThemeDeviceDefaultLight));
        ApplyDarkening(webView, _darkening);

        // The profile must be set before the WebView does anything else.
        _profile = IProfileStore.Instance!.GetOrCreateProfile(_profileName);
        WebViewCompat.SetProfile(webView, _profileName);

        var settings = webView.Settings!;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.AllowFileAccess = false;   // No file:// access from pages.
        settings.AllowContentAccess = false;
        settings.SetGeolocationEnabled(true); // Every request is answered by OnGeolocationPermissionsShowPrompt: denied unless the site was granted (RF-ESC-14).
        settings.MediaPlaybackRequiresUserGesture = true;
        settings.SetSupportMultipleWindows(false);
        if (_userAgent is not null)
        {
            settings.UserAgentString = _userAgent;
        }

        if (_clientHints is not null)
        {
            ApplyClientHints(settings, _clientHints);
        }

        _profile?.CookieManager?.SetAcceptThirdPartyCookies(webView, false); // RF-ESC-13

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

        // Report vertical scrolling so the UI can hide the toolbar while reading (RNF-USA-02).
        // Only the scroll offset is carried, never page content or the URL.
        webView.SetOnScrollChangeListener(new EngineScrollListener(this));

        // The page asked to save a file instead of showing it (RF-NAV-08). Ciron downloads it
        // itself through the tunnel; the WebView must not, so it would otherwise leave the tunnel.
        webView.SetDownloadListener(new EngineDownloadListener(this));

        foreach (var script in _scripts)
        {
            ApplyDocumentStartScript(webView, script);
        }

        ApplyExtensionScripts(webView); // Always after the scripts above (RF-EXT-05).
        ApplyMessageListener(webView);

        _webView = webView;
        _ready.TrySetResult();
        return webView;
    }

    // RF-PER-06: the picture is inverted (hue kept) on the view's own layer, outside the page.
    // Nothing in the DOM, the styles or the media queries changes, so the site cannot notice.
    private static void ApplyDarkening(AWebView webView, bool enabled)
    {
        if (!enabled)
        {
            webView.SetLayerType(LayerType.None, null);
            return;
        }

        var filter = new ColorMatrixColorFilter(
        [
            0.574f, -1.430f, -0.144f, 0f, 255f,
            -0.426f, -0.430f, -0.144f, 0f, 255f,
            -0.426f, -1.430f, 0.856f, 0f, 255f,
            0f, 0f, 0f, 1f, 0f,
        ]);
        var paint = new Paint();
        paint.SetColorFilter(filter);
        webView.SetLayerType(LayerType.Hardware, paint);
    }

    private Task OnUiAsync(Action<AWebView> action)
        => Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_webView is { } webView)
            {
                action(webView);
            }
        }).GetTask();

    // RF-ESC-11: Sec-CH-UA-* headers answer with the uniform profile; the model is never the device's.
    private static void ApplyClientHints(WebSettings settings, ClientHints hints)
    {
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.UserAgentMetadata))
        {
            return; // Older WebViews send no Client Hints once the User-Agent is overridden.
        }

        var brands = new List<UserAgentMetadata.BrandVersion>();
        foreach (var brand in hints.Brands)
        {
            brands.Add(new UserAgentMetadata.BrandVersion.Builder()
                .SetBrand(brand.Brand)!
                .SetMajorVersion(brand.MajorVersion)!
                .SetFullVersion(brand.FullVersion)!
                .Build()!);
        }

        var metadata = new UserAgentMetadata.Builder()
            .SetBrandVersionList(brands)!
            .SetFullVersion(hints.FullVersion)!
            .SetPlatform(hints.Platform)!
            .SetPlatformVersion(hints.PlatformVersion)!
            .SetModel(hints.Model)!
            .SetMobile(hints.Mobile)!
            .SetArchitecture(hints.Architecture)!
            .SetBitness(int.TryParse(hints.Bitness, out var bitness) ? bitness : UserAgentMetadata.BitnessDefault)!
            .SetWow64(false)!
            .Build()!;
        WebSettingsCompat.SetUserAgentMetadata(settings, metadata);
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

        // Bundled test pages never touch the network; unknown paths are refused locally.
        return url.StartsWith(AppAssetsOrigin + "/", StringComparison.Ordinal)
            ? _assetLoader?.ShouldInterceptRequest(request.Url!) ?? Blocked()
            : null;
    }

    private static WebResourceResponse Blocked()
        => new("text/plain", "utf-8", 403, "Blocked by Ciron", new Dictionary<string, string>(), new MemoryStream(Array.Empty<byte>()));

    // Runs on the UI thread (WebViewClient/WebChromeClient callbacks).
    private void UpdateState(AWebView? view, bool? loading = null, string? url = null)
    {
        if (loading is { } value)
        {
            IsLoading = value;
        }

        if (_localPageFor is null && url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            CurrentUri = uri;
        }

        if (view is not null)
        {
            CanGoBack = view.CanGoBack();
            CanGoForward = view.CanGoForward();
            Title = _localPageFor is null ? view.Title : null;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMainFrameFinished(string? url, bool success, string? error, NavigationFailure failure)
    {
        Uri.TryCreate(url, UriKind.Absolute, out var uri);
        NavigationCompleted?.Invoke(this, new NavigationCompletedEventArgs(uri, success, error, failure));
    }

    private static readonly Dictionary<SitePermission, string> AndroidPermissions = new()
    {
        [SitePermission.Location] = global::Android.Manifest.Permission.AccessFineLocation,
        [SitePermission.Camera] = global::Android.Manifest.Permission.Camera,
        [SitePermission.Microphone] = global::Android.Manifest.Permission.RecordAudio,
    };

    private bool IsGranted(string? origin, IReadOnlyList<SitePermission> permissions)
    {
        Uri.TryCreate(origin, UriKind.Absolute, out var uri);
        var args = new PermissionRequestedEventArgs(uri, permissions);
        PermissionRequested?.Invoke(this, args);
        if (!args.Grant || _webView?.Context is not { } context)
        {
            return false;
        }

        // The site is allowed by the user. Android must also have given Ciron the capability; if
        // not, ask for it now (an explicit system dialog) and deny this request: the page can retry.
        var missing = permissions
            .Select(p => AndroidPermissions[p])
            .Where(p => context.CheckSelfPermission(p) != global::Android.Content.PM.Permission.Granted)
            .ToArray();
        if (missing.Length == 0)
        {
            return true;
        }

        (context as global::Android.App.Activity)?.RequestPermissions(missing, 0);
        return false;
    }

    private void OnConsole(string message)
        => ConsoleMessage?.Invoke(this, new ConsoleMessageEventArgs(message));

    // Forwards the WebView's vertical scroll offset to the engine (RNF-USA-02). Carries only the
    // offset in pixels; no page content or URL leaves here.
    private sealed class EngineScrollListener(AndroidWebViewEngine owner) : Java.Lang.Object, global::Android.Views.View.IOnScrollChangeListener
    {
        public void OnScrollChange(global::Android.Views.View? v, int scrollX, int scrollY, int oldScrollX, int oldScrollY)
            => owner.VerticalScrollChanged?.Invoke(owner, scrollY);
    }

    private sealed class EngineDownloadListener(AndroidWebViewEngine owner) : Java.Lang.Object, global::Android.Webkit.IDownloadListener
    {
        public void OnDownloadStart(string? url, string? userAgent, string? contentDisposition, string? mimetype, long contentLength)
        {
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return;
            }

            var name = NameFromDisposition(contentDisposition);
            owner.DownloadRequested?.Invoke(owner, new DownloadRequestedEventArgs(uri, name, mimetype, contentLength < 0 ? 0 : contentLength));
        }

        // The file name the server suggested in Content-Disposition, if any; never used as a path.
        private static string? NameFromDisposition(string? disposition)
        {
            if (string.IsNullOrEmpty(disposition))
            {
                return null;
            }

            var marker = disposition.IndexOf("filename=", StringComparison.OrdinalIgnoreCase);
            if (marker < 0)
            {
                return null;
            }

            var value = disposition[(marker + "filename=".Length)..].Trim().Trim('"');
            var semicolon = value.IndexOf(';', StringComparison.Ordinal);
            return semicolon >= 0 ? value[..semicolon] : value;
        }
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

            // Leaving an error page (back, forward): the tab shows a real page again.
            if (owner._localPageStarting)
            {
                owner._localPageStarting = false;
            }
            else
            {
                owner._localPageFor = null;
            }

            owner.UpdateState(view, loading: true, url: url);
        }

        public override void DoUpdateVisitedHistory(AWebView? view, string? url, bool isReload)
        {
            base.DoUpdateVisitedHistory(view, url, isReload);
            owner.UpdateState(view, url: url);
        }

        public override void OnReceivedError(AWebView? view, IWebResourceRequest? request, WebResourceError? error)
        {
            base.OnReceivedError(view, request, error);
            if (request?.IsForMainFrame == true)
            {
                _mainFrameFailed = true;
                owner.OnMainFrameFinished(request.Url?.ToString(), false, error?.Description?.ToString(), NavigationFailure.Network);
            }
        }

        public override void OnReceivedSslError(AWebView? view, SslErrorHandler? handler, SslError? error)
        {
            // RF-NAV-04: certificate errors are never bypassed. Always cancel, never Proceed().
            handler?.Cancel();
            if (error?.Url is { } url && view?.Url is { } pageUrl && url == pageUrl)
            {
                _mainFrameFailed = true;
                owner.OnMainFrameFinished(url, false, null, NavigationFailure.Certificate);
            }
        }

        public override void OnPageFinished(AWebView? view, string? url)
        {
            base.OnPageFinished(view, url);
            owner._localPageStarting = false;
            owner.UpdateState(view, loading: false, url: url);
            if (!_mainFrameFailed && owner._localPageFor is null)
            {
                owner.OnMainFrameFinished(url, true, null, NavigationFailure.None);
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

        public override void OnReceivedTitle(AWebView? view, string? title)
        {
            base.OnReceivedTitle(view, title);
            owner.UpdateState(view);
        }

        // RF-ESC-14: location, camera and microphone are refused without a dialog unless the
        // user granted them to this site in Ciron AND Android already gave Ciron the permission.
        public override void OnGeolocationPermissionsShowPrompt(string? origin, GeolocationPermissions.ICallback? callback)
        {
            var grant = owner.IsGranted(origin, [SitePermission.Location]);
            callback?.Invoke(origin, grant, false); // retain: false, Ciron decides every time.
        }

        public override void OnPermissionRequest(PermissionRequest? request)
        {
            if (request is null)
            {
                return;
            }

            var wanted = new List<SitePermission>();
            foreach (var resource in request.GetResources() ?? [])
            {
                switch (resource)
                {
                    case PermissionRequest.ResourceVideoCapture:
                        wanted.Add(SitePermission.Camera);
                        break;
                    case PermissionRequest.ResourceAudioCapture:
                        wanted.Add(SitePermission.Microphone);
                        break;
                    default:
                        request.Deny(); // Protected media id, MIDI: never granted.
                        return;
                }
            }

            if (wanted.Count > 0 && owner.IsGranted(request.Origin?.ToString(), wanted))
            {
                request.Grant(request.GetResources());
            }
            else
            {
                request.Deny();
            }
        }
    }

    private sealed class MessageListener(AndroidWebViewEngine engine) : Java.Lang.Object, WebViewCompat.IWebMessageListener
    {
        public void OnPostMessage(AWebView? view, WebMessageCompat? message, global::Android.Net.Uri? sourceOrigin, bool isMainFrame, JavaScriptReplyProxy? replyProxy)
            => engine.OnPageMessage(message?.Data, sourceOrigin?.ToString(), isMainFrame, replyProxy);
    }

    private sealed class StringCallback(TaskCompletionSource<string?> done) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => done.TrySetResult(value?.ToString());
    }

    private sealed class BoolCallback(Action<bool> action) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value)
            => action(value is Java.Lang.Boolean b && b.BooleanValue());
    }
}
