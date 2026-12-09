using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Android.OS;
using Android.Util;
using AndroidX.WebKit;
using Ciron.Shield.Network;
using Java.Util.Concurrent;
using Exception = System.Exception;
using OperationCanceledException = System.OperationCanceledException;
using Process = System.Diagnostics.Process;

namespace Ciron.Android.Shield;

/// <summary>
/// Nivel Máximo prototype (P0.3): runs Arti as a separate process with a SOCKS5 proxy on 127.0.0.1
/// and routes every WebView of the app through it with AndroidX ProxyController (RES-05).
/// There is no direct rule: if Arti is not reachable, pages fail instead of leaking (RF-ESC-03).
/// </summary>
public sealed class ArtiNetwork : IShieldNetwork, IDisposable
{
    /// <summary>Arti is shipped as lib/&lt;abi&gt;/libarti.so so Android installs it executable.</summary>
    public const string BinaryName = "libarti.so";

    private const string LogTag = "Ciron.Arti";
    private const string BootstrappedLine = "Sufficiently bootstrapped";
    private static readonly TimeSpan BootstrapTimeout = TimeSpan.FromMinutes(2);

    private readonly string _nativeLibraryDir;
    private readonly string _dataDir;
    private Process? _process;

    public ArtiNetwork(string nativeLibraryDir, string dataDir)
    {
        _nativeLibraryDir = nativeLibraryDir;
        _dataDir = dataDir;
    }

    public string DisplayName => "Tor (Arti)";

    public event EventHandler<string>? Failed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // SUP-03 / RF-ACT-02: without PROXY_OVERRIDE the WebView cannot be forced through Tor.
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.ProxyOverride))
        {
            throw new ShieldNetworkException("Actualiza Android System WebView desde Google Play: esta versión no permite proteger la conexión.");
        }

        var binary = Path.Combine(_nativeLibraryDir, BinaryName);
        if (!File.Exists(binary))
        {
            throw new ShieldNetworkException("Esta compilación no incluye Tor (Arti) para tu procesador.");
        }

        // Route the WebView to a port where nothing listens yet: until Arti is up every load fails closed.
        var port = GetFreeLoopbackPort();
        await ApplyProxyAsync(port, cancellationToken).ConfigureAwait(false);

        Stop(); // A retry never leaves an older Arti behind.
        var bootstrapped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _process = StartArti(binary, port, bootstrapped);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(BootstrapTimeout);
        try
        {
            await bootstrapped.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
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

    private static async Task ApplyProxyAsync(int port, CancellationToken cancellationToken)
    {
        // "socks://" is the SOCKS scheme documented by AndroidX; in URI form Chromium maps it to
        // SOCKS5, which resolves host names inside the proxy (no local DNS, RF-ESC-05).
        // No AddDirect(): a failure never turns into a direct connection. RemoveImplicitRules()
        // also sends localhost/link-local through Tor, so pages cannot probe the local network.
        var config = new ProxyConfig.Builder()
            .AddProxyRule($"socks://127.0.0.1:{port}")!
            .RemoveImplicitRules()!
            .Build();

        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            ProxyController.Instance!.SetProxyOverride(config, new MainThreadExecutor(), new Java.Lang.Runnable(() => applied.TrySetResult()));
        }
        catch (Exception ex)
        {
            throw new ShieldNetworkException("Android System WebView rechazó la configuración del proxy.", ex);
        }

        await applied.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Stop()
    {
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
