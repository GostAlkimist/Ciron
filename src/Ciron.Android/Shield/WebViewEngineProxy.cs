using AndroidX.WebKit;
using Ciron.Shield.Network;
using Android.OS;
using Ciron.Shield;
using Java.Util.Concurrent;
using Exception = System.Exception;

namespace Ciron.Android.Shield;

/// <summary>
/// Points every WebView of the app at a proxy on 127.0.0.1 with AndroidX ProxyController
/// (RES-05: global for the app). No direct rule and no bypass list: if the local proxy is not
/// there, loads fail instead of leaking (RF-ESC-03).
/// </summary>
public sealed class WebViewEngineProxy : IEngineProxy
{
    public string? UnavailableReason
        => WebViewFeature.IsFeatureSupported(WebViewFeature.ProxyOverride) ? null : ShieldMessages.EngineProxyUnavailable;

    public async Task ApplyAsync(EngineProxyScheme scheme, int loopbackPort, CancellationToken cancellationToken)
    {
        if (UnavailableReason is { } reason)
        {
            throw new ShieldNetworkException(reason);
        }

        // Chromium rule syntax: "socks://" is SOCKS5 with names resolved by the proxy; "http://" is
        // an HTTP proxy that receives CONNECT for https. RemoveImplicitRules() also sends
        // localhost and link-local through the proxy, so pages cannot probe the local network.
        var rule = scheme == EngineProxyScheme.Socks5
            ? $"socks://127.0.0.1:{loopbackPort}"
            : $"http://127.0.0.1:{loopbackPort}";
        var config = new ProxyConfig.Builder()
            .AddProxyRule(rule)!
            .RemoveImplicitRules()!
            .Build();

        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            ProxyController.Instance!.SetProxyOverride(config, new MainThreadExecutor(), new Java.Lang.Runnable(() => applied.TrySetResult()));
        }
        catch (Exception ex)
        {
            throw new ShieldNetworkException(ShieldMessages.EngineProxyUnavailable, ex);
        }

        await applied.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class MainThreadExecutor : Java.Lang.Object, IExecutor
    {
        private readonly Handler _handler = new(Looper.MainLooper!);

        public void Execute(Java.Lang.IRunnable? command)
        {
            if (command is not null)
            {
                _handler.Post(command);
            }
        }
    }
}
