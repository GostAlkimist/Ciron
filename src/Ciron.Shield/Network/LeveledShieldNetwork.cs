using System.Net.Security;
using System.Net.Sockets;
using Ciron.Shield.Resources;

namespace Ciron.Shield.Network;

public enum EngineProxyScheme
{
    Http,
    Socks5,
}

/// <summary>
/// Routes every web engine of the app through a proxy on 127.0.0.1 (RES-05: global on Android).
/// Implementations add no direct rule and return only once the engine applied the proxy.
/// </summary>
public interface IEngineProxy
{
    /// <summary>User-facing reason when the engine cannot be proxied; null when it can.</summary>
    string? UnavailableReason { get; }

    Task ApplyAsync(EngineProxyScheme scheme, int loopbackPort, CancellationToken cancellationToken);
}

public enum ProxyTestFailure
{
    None,
    InvalidSettings,
    Unreachable,
    Authentication,
    Timeout,
    Tunnel,
}

/// <summary>Result of a proxy test, with a user-facing message when it failed.</summary>
/// <summary>A protected network that exposes a SOCKS5 proxy on 127.0.0.1 (Arti).</summary>
public interface ILocalSocksNetwork
{
    /// <summary>The port while the network is running; null otherwise.</summary>
    int? SocksPort { get; }
}

/// <summary>
/// Gives Ciron's own requests (list and extension updates) the same route as the pages
/// (RI-COM-01): the tunnel of the level in use, never a direct connection of their own.
/// </summary>
public interface ITunnelConnectorProvider
{
    /// <summary>The route of the running network, or null when no network is running.</summary>
    IUpstreamConnector? TunnelConnector { get; }
}

public sealed record ProxyTestResult(bool Succeeded, string? Message = null, ProxyTestFailure Failure = ProxyTestFailure.None);

/// <summary>What the settings screen needs from the network layer (CU-07).</summary>
public interface IShieldNetworkConfigurator
{
    ShieldNetworkSettings Settings { get; }

    /// <summary>Stores the choice. It takes effect the next time the Shield connects.</summary>
    void Configure(ShieldNetworkSettings settings);

    /// <summary>Opens a TLS connection to <paramref name="testHost"/> through the proxy, without applying it.</summary>
    Task<ProxyTestResult> TestProxyAsync(ProxySettings proxy, string testHost, CancellationToken cancellationToken = default);
}

/// <summary>
/// The network layer with its three levels (RF-ESC-02, RF-ESC-04, RF-ESC-05):
/// Máximo delegates to the Tor network; Estándar and Reducido point the engine at a
/// <see cref="LocalRelayProxy"/> whose only route is the user's proxy or a direct connection with
/// DNS over HTTPS. The level only changes through <see cref="Configure"/> (a user action): there
/// is no automatic step down (RF-ESC-03, RF-ESC-19).
/// </summary>
public sealed class LeveledShieldNetwork : IShieldNetwork, IShieldNetworkConfigurator, ITunnelConnectorProvider, IAsyncDisposable
{
    private static readonly TimeSpan ProxyTimeout = TimeSpan.FromSeconds(20);

    private readonly IShieldNetwork _maximum;
    private readonly IEngineProxy _engineProxy;
    private readonly Func<IDohResolver> _dohFactory;
    private readonly object _gate = new();
    private ShieldNetworkSettings _settings = ShieldNetworkSettings.Default;
    private ShieldLevel? _running;
    private LocalRelayProxy? _relay;
    private IDisposable? _resolver;
    private IUpstreamConnector? _connector;

    public LeveledShieldNetwork(IShieldNetwork maximum, IEngineProxy engineProxy, Func<IDohResolver>? dohFactory = null)
    {
        ArgumentNullException.ThrowIfNull(maximum);
        ArgumentNullException.ThrowIfNull(engineProxy);

        _maximum = maximum;
        _engineProxy = engineProxy;
        _dohFactory = dohFactory ?? (() => new DohResolver());
        _maximum.Failed += (_, reason) =>
        {
            if (_running == ShieldLevel.Maximum)
            {
                Failed?.Invoke(this, reason);
            }
        };
    }

    public ShieldNetworkSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    public string DisplayName => Settings.Level switch
    {
        ShieldLevel.Standard => ShieldStrings.Network_Standard,
        ShieldLevel.Reduced => ShieldStrings.Network_Reduced,
        _ => _maximum.DisplayName,
    };

    public event EventHandler<string>? Failed;

    public IUpstreamConnector? TunnelConnector => _running switch
    {
        ShieldLevel.Maximum => _maximum is ILocalSocksNetwork { SocksPort: { } port }
            ? new Socks5Connector(new ProxySettings(ProxyKind.Socks5, "127.0.0.1", port))
            : null,
        null => null,
        _ => _connector,
    };

    public void Configure(ShieldNetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.IsValid)
        {
            throw new ArgumentException(ShieldStrings.Proxy_Missing, nameof(settings));
        }

        lock (_gate)
        {
            _settings = settings;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        var settings = Settings;

        if (settings.Level == ShieldLevel.Maximum)
        {
            _running = ShieldLevel.Maximum;
            try
            {
                await _maximum.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _running = null;
                throw;
            }

            return;
        }

        if (_engineProxy.UnavailableReason is { } reason)
        {
            throw new ShieldNetworkException(reason);
        }

        IUpstreamConnector connector;
        if (settings.Level == ShieldLevel.Standard)
        {
            if (settings.Proxy is not { IsValid: true } proxy)
            {
                throw new ShieldNetworkException(ShieldStrings.Proxy_Missing);
            }

            await EnsureProxyReachableAsync(proxy, cancellationToken).ConfigureAwait(false);
            connector = CreateConnector(proxy);
        }
        else
        {
            var resolver = _dohFactory();
            _resolver = resolver as IDisposable;
            connector = new DirectDohConnector(resolver);
        }

        var relay = new LocalRelayProxy(connector);
        relay.Stopped += (_, _) =>
        {
            if (ReferenceEquals(_relay, relay))
            {
                Failed?.Invoke(this, ShieldStrings.Relay_Stopped);
            }
        };

        try
        {
            relay.Start();
            _relay = relay;
            _connector = connector;
            await _engineProxy.ApplyAsync(EngineProxyScheme.Http, relay.Port, cancellationToken).ConfigureAwait(false);
            _running = settings.Level;
        }
        catch
        {
            await StopAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task StopAsync()
    {
        var was = _running;
        _running = null;
        _connector = null;
        var relay = Interlocked.Exchange(ref _relay, null);
        if (relay is not null)
        {
            await relay.DisposeAsync().ConfigureAwait(false);
        }

        Interlocked.Exchange(ref _resolver, null)?.Dispose();
        if (was == ShieldLevel.Maximum)
        {
            await _maximum.StopAsync().ConfigureAwait(false);
        }
    }

    public async Task<ProxyTestResult> TestProxyAsync(ProxySettings proxy, string testHost, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (!proxy.IsValid)
        {
            return new ProxyTestResult(false, ShieldStrings.Proxy_Missing, ProxyTestFailure.InvalidSettings);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProxyTimeout);
        try
        {
            var stream = await CreateConnector(proxy).ConnectAsync(testHost, 443, timeout.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                // A full TLS handshake with certificate validation proves the tunnel reaches the site.
                using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = testHost }, timeout.Token).ConfigureAwait(false);
            }

            return new ProxyTestResult(true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProxyTestResult(false, ShieldStrings.Proxy_Test_Timeout, ProxyTestFailure.Timeout);
        }
        catch (ProxyAuthenticationException)
        {
            return new ProxyTestResult(false, ShieldStrings.Proxy_Test_Auth, ProxyTestFailure.Authentication);
        }
        catch (SocketException)
        {
            return new ProxyTestResult(false, ShieldStrings.Proxy_Unreachable, ProxyTestFailure.Unreachable);
        }
        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
        {
            return new ProxyTestResult(false, ShieldStrings.Proxy_Test_Failed, ProxyTestFailure.Tunnel);
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private static IUpstreamConnector CreateConnector(ProxySettings proxy)
        => proxy.Kind == ProxyKind.Socks5 ? new Socks5Connector(proxy) : new HttpConnectConnector(proxy);

    // CU-07: "si falla, no navega". The Shield does not become Active with a proxy nobody answers at.
    private static async Task EnsureProxyReachableAsync(ProxySettings proxy, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProxyTimeout);
        try
        {
            var stream = await UpstreamTcp.OpenAsync(proxy.Host, proxy.Port, timeout.Token).ConfigureAwait(false);
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or IOException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ShieldNetworkException(ShieldStrings.Proxy_Unreachable, ex);
        }
    }
}
