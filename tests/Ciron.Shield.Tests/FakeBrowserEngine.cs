using Ciron.Engine;

namespace Ciron.Shield.Tests;

/// <summary>In-memory engine that records scripts and lets tests fire requests.</summary>
internal sealed class FakeBrowserEngine : IBrowserEngine
{
    public List<string> Scripts { get; } = [];

    public List<Uri> Navigations { get; } = [];

    public string? UserAgent { get; private set; }

    public bool IsInitialized => true;

    public event EventHandler<RequestStartingEventArgs>? RequestStarting;

    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler<ConsoleMessageEventArgs>? ConsoleMessage;

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Navigations.Add(uri);
        return Task.CompletedTask;
    }

    public void AddDocumentStartScript(string script) => Scripts.Add(script);

    public void SetUserAgent(string userAgent) => UserAgent = userAgent;

    public Task ClearAllDataAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Simulates a request leaving the engine; returns true when it was blocked.</summary>
    public bool FireRequest(string url = "https://example.org/")
    {
        var args = new RequestStartingEventArgs(new Uri(url), isMainFrame: true, method: "GET");
        RequestStarting?.Invoke(this, args);
        return args.Block;
    }

    public void RaiseConsole(string message) => ConsoleMessage?.Invoke(this, new ConsoleMessageEventArgs(message));

    public void RaiseNavigationCompleted(Uri uri) => NavigationCompleted?.Invoke(this, new NavigationCompletedEventArgs(uri, true, null));
}
