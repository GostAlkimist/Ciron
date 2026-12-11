using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Android.Util;
using Ciron.Shield.Network;
using Exception = System.Exception;
using OperationCanceledException = System.OperationCanceledException;
using Process = System.Diagnostics.Process;

namespace Ciron.Android.Shield;

/// <summary>
/// Nivel Máximo prototype (P0.3): runs Arti as a separate process with a SOCKS5 proxy on 127.0.0.1
/// and routes every WebView of the app through it with AndroidX ProxyController (RES-05).
/// There is no direct rule: if Arti is not reachable, pages fail instead of leaking (RF-ESC-03).
/// </summary>
public sealed class ArtiNetwork : IShieldNetwork, ILocalSocksNetwork, IDisposable
{
    /// <summary>Arti is shipped as lib/&lt;abi&gt;/libarti.so so Android installs it executable.</summary>
    public const string BinaryName = "libarti.so";

    private const string LogTag = "Ciron.Arti";
    private const string BootstrappedLine = "Sufficiently bootstrapped";
    private static readonly TimeSpan BootstrapTimeout = TimeSpan.FromMinutes(2);

    private readonly string _nativeLibraryDir;
    private readonly string _dataDir;
    private readonly IEngineProxy _engineProxy;
    private Process? _process;

    public ArtiNetwork(string nativeLibraryDir, string dataDir, IEngineProxy engineProxy)
    {
        _engineProxy = engineProxy;
        _nativeLibraryDir = nativeLibraryDir;
        _dataDir = dataDir;
    }

    public string DisplayName => "Tor (Arti)";

    /// <summary>Arti's SOCKS5 port once it is bootstrapped; Ciron's own requests use it too (RI-COM-01).</summary>
    public int? SocksPort { get; private set; }

    public event EventHandler<string>? Failed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // SUP-03 / RF-ACT-02: without PROXY_OVERRIDE the WebView cannot be forced through Tor.
        if (_engineProxy.UnavailableReason is { } unavailable)
        {
            throw new ShieldNetworkException(unavailable);
        }

        var binary = Path.Combine(_nativeLibraryDir, BinaryName);
        if (!File.Exists(binary))
        {
            throw new ShieldNetworkException("Esta compilación no incluye Tor (Arti) para tu procesador.");
        }

        // Route the WebView to a port where nothing listens yet: until Arti is up every load fails closed.
        var port = GetFreeLoopbackPort();
        // SOCKS5 with names resolved inside Tor (no local DNS, RF-ESC-05); no direct rule.
        await _engineProxy.ApplyAsync(EngineProxyScheme.Socks5, port, cancellationToken).ConfigureAwait(false);

        Stop(); // A retry never leaves an older Arti behind.
        var bootstrapped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _process = StartArti(binary, port, bootstrapped);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(BootstrapTimeout);
        try
        {
            await bootstrapped.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            SocksPort = port;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Stop();
            throw new ShieldNetworkException("Tor no terminó de conectarse en 2 minutos. Revisa tu conexión a internet.");
        }
        catch
        {
            Stop();
            throw;
        }
    }

    public Task StopAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    public void Dispose() => Stop();

    private Process StartArti(string binary, int port, TaskCompletionSource bootstrapped)
    {
        var configPath = WriteConfig(port);
        var info = new ProcessStartInfo(binary)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _dataDir,
        };
        info.ArgumentList.Add("proxy");
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(configPath);
        info.Environment["HOME"] = _dataDir;

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };

        // Arti's own log is scrubbed of addresses (safelog); no URL ever reaches it.
        void OnLine(object? sender, DataReceivedEventArgs e)
        {
            if (e.Data is null)
            {
                return;
            }

            Log.Info(LogTag, e.Data);
            if (e.Data.Contains(BootstrappedLine, StringComparison.Ordinal))
            {
                bootstrapped.TrySetResult();
            }
        }

        process.OutputDataReceived += OnLine;
        process.ErrorDataReceived += OnLine;
        process.Exited += (_, _) =>
        {
            var reason = "Tor (Arti) se detuvo.";
            bootstrapped.TrySetException(new ShieldNetworkException(reason));

            // Only the current process reports a failure; one that Stop() replaced stays silent.
            if (ReferenceEquals(_process, process))
            {
                Failed?.Invoke(this, reason);
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new ShieldNetworkException("No se pudo iniciar Tor (Arti) en este equipo.", ex);
        }

        // Tor's bootstrap is CPU-heavy. On a low-end (Android Go / single-core) phone it can starve
        // the UI thread and trigger "Ciron no responde" (ANR) at start-up. Run Arti at background
        // priority so the OS always lets the foreground UI thread run first; Tor still connects, just
        // yielding the CPU when the interface needs it.
        try
        {
            global::Android.OS.Process.SetThreadPriority(process.Id, global::Android.OS.ThreadPriority.Background);
        }
        catch (Java.Lang.Exception)
        {
            // Best effort: some devices refuse to renice; the shield still works, just at normal priority.
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private string WriteConfig(int port)
    {
        var cache = Path.Combine(_dataDir, "cache");
        var state = Path.Combine(_dataDir, "state");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(state);

        // The app's private directory is protected by the Android sandbox, but its parents are
        // owned by "system", which Arti's permission checker (fs-mistrust) rejects. Hence the override.
        var config = $"""
            [proxy]
            socks_listen = "127.0.0.1:{port}"

            [storage]
            cache_dir = "{cache}"
            state_dir = "{state}"
            port_info_file = ""

            [storage.permissions]
            dangerously_trust_everyone = true

            [logging]
            console = "info"
            """;
        var path = Path.Combine(_dataDir, "arti.toml");
        File.WriteAllText(path, config);
        return path;
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Stop()
    {
        SocksPort = null;
        var process = Interlocked.Exchange(ref _process, null);
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
