using Ciron.Engine;
using Ciron.Shield.Network;

namespace Ciron.Tests.Fakes;

/// <summary>In-memory engine that records what it was asked to do and lets tests fire events.</summary>
internal sealed class FakeBrowserEngine(string containerId = "test") : IBrowserEngine
{
    public string ContainerId { get; } = containerId;

    public List<string> Scripts { get; } = [];

    public List<Uri> Navigations { get; } = [];

    public List<string> Actions { get; } = [];

    public string? LocalPage { get; private set; }

    public string? UserAgent { get; private set; }

    public bool SupportsDocumentStart { get; set; } = true;

    public bool Disposed { get; private set; }

    public bool IsInitialized => true;

    public Uri? CurrentUri { get; set; }

    public string? Title { get; set; }

    public bool CanGoBack { get; set; }

    public bool CanGoForward { get; set; }

    public bool IsLoading { get; set; }

    public event EventHandler<RequestStartingEventArgs>? RequestStarting;

    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler? StateChanged;

    public event EventHandler<ConsoleMessageEventArgs>? ConsoleMessage;

    public event EventHandler<PermissionRequestedEventArgs>? PermissionRequested;

    public event EventHandler<DownloadRequestedEventArgs>? DownloadRequested;

    public event EventHandler<int>? VerticalScrollChanged;

    /// <summary>Simulates the page scrolling to the given vertical offset.</summary>
    public void Scroll(int y) => VerticalScrollChanged?.Invoke(this, y);

    /// <summary>Simulates a page asking to download a file; returns whether Ciron took it.</summary>
    public bool AskDownload(string uri, string? name = null, string? mime = null, long length = 0)
    {
        var args = new DownloadRequestedEventArgs(new Uri(uri), name, mime, length);
        DownloadRequested?.Invoke(this, args);
        return args.Handled;
    }

    /// <summary>Simulates a page asking for capabilities; returns true when granted.</summary>
    public bool AskPermission(string? origin, params SitePermission[] permissions)
    {
        var args = new PermissionRequestedEventArgs(origin is null ? null : new Uri(origin), permissions);
        PermissionRequested?.Invoke(this, args);
        return args.Grant;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Navigations.Add(uri);
        CurrentUri = uri;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public bool PageDarkening { get; private set; }

    /// <summary>What <see cref="EvaluateScriptAsync"/> answers.</summary>
    public string? ScriptResult { get; set; }

    public List<string> EvaluatedScripts { get; } = [];

    public void SetPageDarkening(bool enabled) => PageDarkening = enabled;

    public Task<string?> EvaluateScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        EvaluatedScripts.Add(script);
        return Task.FromResult(ScriptResult);
    }

    public Task GoBackAsync() => Record("back");

    public Task GoForwardAsync() => Record("forward");

    public Task ReloadAsync() => Record("reload");

    public Task StopAsync() => Record("stop");

    public Task ShowLocalPageAsync(string html, Uri failedUri)
    {
        LocalPage = html;
        Actions.Add("local-page");
        return Task.CompletedTask;
    }

    public void AddDocumentStartScript(string script)
    {
        if (!SupportsDocumentStart)
        {
            throw new NotSupportedException();
        }

        Scripts.Add(script);
    }

    /// <summary>Extension scripts as last set; they run after <see cref="Scripts"/>.</summary>
    public IReadOnlyList<string> ExtensionScripts { get; private set; } = [];

    public void SetExtensionScripts(IReadOnlyList<string> scripts) => ExtensionScripts = [.. scripts];

    public string? MessageObjectName { get; private set; }

    public Func<WebMessage, Task<string?>>? MessageHandler { get; private set; }

    public void SetWebMessageHandler(string objectName, Func<WebMessage, Task<string?>>? handler)
    {
        MessageObjectName = objectName;
        MessageHandler = handler;
    }

    /// <summary>A page posts a message through the engine's object.</summary>
    public Task<string?> PostFromPage(string body, string origin, bool isMainFrame = true)
        => MessageHandler?.Invoke(new WebMessage(body, origin, isMainFrame)) ?? Task.FromResult<string?>(null);

    public void SetUserAgent(string userAgent) => UserAgent = userAgent;

    public ClientHints? ClientHints { get; private set; }

    public IReadOnlyDictionary<string, string>? NavigationHeaders { get; private set; }

    public void SetClientHints(ClientHints hints) => ClientHints = hints;

    public void SetNavigationHeaders(IReadOnlyDictionary<string, string> headers) => NavigationHeaders = headers;

    public Task ClearAllDataAsync(CancellationToken cancellationToken = default) => Record("clear");

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    /// <summary>Simulates a request leaving the engine; returns true when it was blocked.</summary>
    public bool FireRequest(string url = "https://example.org/", bool isMainFrame = true)
    {
        var args = new RequestStartingEventArgs(new Uri(url), isMainFrame, method: "GET");
        RequestStarting?.Invoke(this, args);
        return args.Block;
    }

    public void RaiseConsole(string message) => ConsoleMessage?.Invoke(this, new ConsoleMessageEventArgs(message));

    public void RaiseNavigationCompleted(Uri uri, bool success = true, NavigationFailure failure = NavigationFailure.None)
        => NavigationCompleted?.Invoke(this, new NavigationCompletedEventArgs(uri, success, null, failure));

    private Task Record(string action)
    {
        Actions.Add(action);
        return Task.CompletedTask;
    }
}

/// <summary>Factory that hands out fake engines and counts data wipes.</summary>
internal sealed class FakeEngineFactory : IBrowserEngineFactory
{
    public List<FakeBrowserEngine> Created { get; } = [];

    /// <summary>Number of engines that existed at each call to DeleteAllDataAsync.</summary>
    public List<int> DeleteAllCalls { get; } = [];

    public string? IsolationUnavailableReason { get; set; }

    public IBrowserEngine Create(string containerId)
    {
        var engine = new FakeBrowserEngine(containerId);
        Created.Add(engine);
        return engine;
    }

    public Task DeleteAllDataAsync(CancellationToken cancellationToken = default)
    {
        DeleteAllCalls.Add(Created.Count);
        return Task.CompletedTask;
    }
}

/// <summary>Protected network whose start result the test controls; each retry is a new attempt.</summary>
internal sealed class FakeShieldNetwork : IShieldNetwork
{
    private TaskCompletionSource _start = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string DisplayName => "Prueba";

    public int StartCalls { get; private set; }

    public event EventHandler<string>? Failed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        StartCalls++;
        return _start.Task.WaitAsync(cancellationToken);
    }

    public int StopCalls { get; private set; }

    public Task StopAsync()
    {
        StopCalls++;
        return Task.CompletedTask;
    }

    public void CompleteStart() => _start.SetResult();

    public void FailStart(Exception ex) => _start.SetException(ex);

    public void FailLater(string reason) => Failed?.Invoke(this, reason);

    /// <summary>Prepares the next attempt after a failed or finished one.</summary>
    public void Reset() => _start = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>Network settings holder: remembers what was configured and which proxies were tried.</summary>
internal sealed class FakeNetworkConfigurator : IShieldNetworkConfigurator
    {
        public ShieldNetworkSettings Settings { get; private set; } = ShieldNetworkSettings.Default;

        public List<(ProxySettings Proxy, string Host)> Tests { get; } = [];

        public void Configure(ShieldNetworkSettings settings) => Settings = settings;

        public Task<ProxyTestResult> TestProxyAsync(ProxySettings proxy, string testHost, CancellationToken cancellationToken = default)
        {
            Tests.Add((proxy, testHost));
            return Task.FromResult(new ProxyTestResult(true));
        }
    }
