using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Jint;
using Jint.Native;
using Jint.Runtime;

namespace Ciron.Extensions.Runtime;

/// <summary>Limits for one event of a background script (RF-EXT-06).</summary>
public sealed record BackgroundLimits
{
    public TimeSpan EventTime { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Bytes the script may allocate while handling one event.</summary>
    public long EventMemoryBytes { get; init; } = 48L * 1024 * 1024;

    public int Recursion { get; init; } = 200;

    public int Statements { get; init; } = 5_000_000;

    /// <summary>How long a message waits for an answer the script promised to send later.</summary>
    public TimeSpan ResponseTime { get; init; } = TimeSpan.FromSeconds(15);

    public int MaxResponseBytes { get; init; } = 2 * 1024 * 1024;

    public static BackgroundLimits Default { get; } = new();
}

public sealed record ContextMenuItem(string ExtensionId, string ExtensionName, string Id, string Title, IReadOnlyList<string> Contexts)
{
    public bool AppliesTo(bool hasSelection, bool hasLink)
        => Contexts.Contains("all") || Contexts.Contains("page")
           || (hasSelection && Contexts.Contains("selection")) || (hasLink && Contexts.Contains("link"));
}

public sealed record BackgroundLogEntry(DateTimeOffset When, string Level, string Text);

/// <summary>
/// Runs one extension's background script in Jint (RF-EXT-06). The script sees only the level 1
/// API defined by the prelude: no .NET types, no files, no real clock zone or locale, and no network
/// except <c>fetch</c>, which goes through <see cref="ExtensionNetworkGate"/> (permission + Shield
/// tunnel). Each event runs under time, memory, statement and recursion limits; exceeding one
/// suspends the extension.
/// </summary>
public sealed class BackgroundHost : IDisposable
{
    public const int MaxLogEntries = 100;

    private static readonly Lazy<string> Prelude = new(() => ReadResource("background.js"));

    private readonly Lock _gate = new();
    private readonly InstalledExtension _extension;
    private readonly ExtensionStorageArea _storage;
    private readonly ExtensionNetworkGate? _network;
    private readonly BackgroundLimits _limits;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> _responses = new();
    private readonly Queue<BackgroundLogEntry> _log = new();
    private readonly CancellationTokenSource _stopped = new();
    private Jint.Engine? _engine;
    private JsValue? _dispatch;
    private List<ContextMenuItem> _menus = [];
    private long _messageSeq;

    /// <summary>
    /// Functions of Ciron itself offered to extensions that are part of Ciron (RF-QR-06). The
    /// provider decides, per extension, what exists; for any other extension nothing does.
    /// </summary>
    public Func<string, JsonNode?, (bool Found, JsonNode? Value)>? InternalFunctions { get; init; }

    /// <summary>Names of the internal API groups this extension holds (empty for ordinary extensions).</summary>
    public IReadOnlyList<string> InternalApis { get; init; } = [];

    public BackgroundHost(InstalledExtension extension, ExtensionStorageArea storage, ExtensionNetworkGate? network, BackgroundLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(storage);
        _extension = extension;
        _storage = storage;
        _network = network;
        _limits = limits ?? BackgroundLimits.Default;
    }

    public string ExtensionId => _extension.Id;

    /// <summary>Set when a limit was exceeded: the script no longer runs (RF-EXT-06).</summary>
    public string? SuspendedReason { get; private set; }

    public bool IsSuspended => SuspendedReason is not null;

    public bool IsRunning => _engine is not null && !IsSuspended;

    /// <summary>Raised once, when the script is suspended for exceeding a limit.</summary>
    public event EventHandler<string>? Suspended;

    public event EventHandler? MenusChanged;

    public IReadOnlyList<ContextMenuItem> Menus
    {
        get
        {
            lock (_gate)
            {
                return [.. _menus];
            }
        }
    }

    public IReadOnlyList<BackgroundLogEntry> Log
    {
        get
        {
            lock (_log)
            {
                return [.. _log];
            }
        }
    }

    /// <summary>Loads the background script and fires onInstalled/onStartup. False if it could not start.</summary>
    public bool Start(string installedReason = "startup")
    {
        var source = _extension.Manifest.BackgroundScript is { } path ? _extension.Text(path) : null;
        if (source is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (_engine is not null || IsSuspended)
            {
                return false;
            }

            var engine = new Jint.Engine(options =>
            {
                options.Strict(true);
                options.TimeoutInterval(_limits.EventTime);
                options.LimitMemory(_limits.EventMemoryBytes);
                options.LimitRecursion(_limits.Recursion);
                options.MaxStatements(_limits.Statements);
                options.MaxArraySize(1_000_000);
                options.RegexTimeoutInterval(TimeSpan.FromMilliseconds(500));
                options.DisableStringCompilation(true); // No eval / new Function, as in Manifest V3.
                // The script never learns the device's real zone or language (CLAUDE.md rule 6).
                options.LocalTimeZone(TimeZoneInfo.Utc);
                options.Culture(CultureInfo.InvariantCulture);
            });
            _engine = engine;
            if (!Guarded(() =>
                {
                    var prelude = engine.Evaluate(Prelude.Value, "ciron:background-prelude");
                    _dispatch = engine.Invoke(prelude, new Func<string, string?, string?>(HostCall));
                    engine.Execute(source, _extension.Manifest.BackgroundScript ?? "background.js");
                }))
            {
                return false;
            }
        }

        Dispatch("installed", new JsonObject { ["reason"] = installedReason });
        Dispatch("startup", null);
        return IsRunning;
    }

    /// <summary>
    /// Delivers a message to runtime.onMessage and returns the answer (null when nobody answered).
    /// </summary>
    public Task<JsonNode?> SendMessageAsync(JsonNode? message, JsonObject sender, CancellationToken cancellationToken = default)
        => RequestAsync("message", new JsonObject { ["message"] = message?.DeepClone(), ["sender"] = sender }, cancellationToken);

    /// <summary>Fires an internal event (for extensions that are part of Ciron) and returns the listener's answer.</summary>
    public Task<JsonNode?> RaiseInternalAsync(string eventName, JsonNode? payload, CancellationToken cancellationToken = default)
        => RequestAsync("internal", new JsonObject { ["name"] = eventName, ["payload"] = payload?.DeepClone() }, cancellationToken);

    private async Task<JsonNode?> RequestAsync(string kind, JsonObject payload, CancellationToken cancellationToken)
    {
        if (!IsRunning)
        {
            return null;
        }

        var id = Interlocked.Increment(ref _messageSeq);
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses[id] = completion;
        try
        {
            payload["id"] = id;
            Dispatch(kind, payload);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopped.Token);
            timeout.CancelAfter(_limits.ResponseTime);
            try
            {
                return await completion.Task.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }
        finally
        {
            _responses.TryRemove(id, out _);
        }
    }

    /// <summary>Fires contextMenus.onClicked.</summary>
    public void ClickMenu(string menuItemId, string? selectionText, Uri? pageUri, Uri? linkUri)
    {
        var info = new JsonObject { ["menuItemId"] = menuItemId, ["editable"] = false };
        if (selectionText is not null)
        {
            info["selectionText"] = selectionText;
        }

        if (pageUri is not null)
        {
            info["pageUrl"] = pageUri.AbsoluteUri;
        }

        if (linkUri is not null)
        {
            info["linkUrl"] = linkUri.AbsoluteUri;
        }

        var tab = new JsonObject();
        if (pageUri is not null)
        {
            tab["url"] = pageUri.AbsoluteUri;
        }

        Dispatch("menu", new JsonObject { ["info"] = info, ["tab"] = tab });
    }

    public void Dispose()
    {
        _stopped.Cancel();
        lock (_gate)
        {
            _engine?.Dispose();
            _engine = null;
            _dispatch = null;
            _menus = [];
        }

        foreach (var pending in _responses.Values)
        {
            pending.TrySetResult(null);
        }

        _stopped.Dispose();
    }

    private void Dispatch(string kind, JsonNode? payload)
    {
        lock (_gate)
        {
            if (_engine is not { } engine || _dispatch is not { } dispatch || IsSuspended)
            {
                return;
            }

            Guarded(() => engine.Invoke(dispatch, kind, payload?.ToJsonString()));
        }
    }

    /// <summary>Runs script code under the limits. A limit exceeded suspends the extension; a script error is only logged.</summary>
    private bool Guarded(Action run)
    {
        try
        {
            run();
            _engine?.Advanced.ProcessTasks();
            return true;
        }
        catch (JavaScriptException e)
        {
            AddLog("error", e.Message);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or MemoryLimitExceededException or RecursionDepthOverflowException
                                      or StatementsCountOverflowException or ExecutionCanceledException or InsufficientExecutionStackException)
        {
            Suspend(e switch
            {
                TimeoutException or StatementsCountOverflowException or ExecutionCanceledException => "time",
                MemoryLimitExceededException => "memory",
                _ => "recursion",
            });
            return false;
        }
        catch (Exception e) when (e is JintException or Acornima.ParseErrorException or InvalidOperationException or ArgumentException or JsonException)
        {
            AddLog("error", e.Message);
            return !IsSuspended;
        }
    }

    private void Suspend(string reason)
    {
        if (IsSuspended)
        {
            return;
        }

        SuspendedReason = reason;
        _engine?.Dispose();
        _engine = null;
        _dispatch = null;
        _menus = [];
        AddLog("error", "suspended: " + reason);
        foreach (var pending in _responses.Values)
        {
            pending.TrySetResult(null);
        }

        // Outside the script's stack: listeners may tear this host down.
        _ = Task.Run(() =>
        {
            Suspended?.Invoke(this, reason);
            MenusChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>The only door from the script to the host. Arguments and results are JSON text.</summary>
    private string? HostCall(string op, string? json)
    {
        JsonNode? args = string.IsNullOrEmpty(json) ? null : JsonNode.Parse(json);
        switch (op)
        {
            case "info":
                return new JsonObject
                {
                    ["id"] = _extension.Id,
                    ["internal"] = new JsonArray([.. InternalApis.Select(a => (JsonNode)a)]),
                    ["manifest"] = new JsonObject
                    {
                        ["manifest_version"] = 3,
                        ["name"] = _extension.Manifest.Name,
                        ["version"] = _extension.Manifest.Version.ToString(),
                        ["description"] = _extension.Manifest.Description,
                    },
                }.ToJsonString();
            case "log":
                AddLog(args?["level"]?.GetValue<string>() ?? "log", args?["text"]?.GetValue<string>() ?? string.Empty);
                return null;
            case "storage.get" or "storage.set" or "storage.remove" or "storage.clear" when !_extension.Manifest.Has("storage"):
                return Error("storage permission is missing");
            case "storage.get":
                return Value(_storage.GetAll());
            case "storage.set":
                return _storage.Set(args) is { } error ? Error(error) : null;
            case "storage.remove":
                _storage.Remove(args);
                return null;
            case "storage.clear":
                _storage.Clear();
                return null;
            case "rules.enabled":
                return Value(new JsonArray([.. _extension.Manifest.RuleResources.Where(r => r.Enabled).Select(r => (JsonNode)r.Id)]));
            case "menus.set":
                SetMenus(_extension.Manifest.Has("contextMenus") ? args as JsonArray : null);
                return null;
            case "respond":
                if (args?["id"]?.GetValue<long>() is { } id && _responses.TryGetValue(id, out var completion))
                {
                    var answered = args["answered"]?.GetValue<bool>() == true;
                    var value = answered ? args["value"]?.DeepClone() : null;
                    completion.TrySetResult(value is not null && value.ToJsonString().Length > _limits.MaxResponseBytes ? null : value);
                }

                return null;
            case "fetch":
                StartFetch(args);
                return null;
            case "internal":
                var name = args?["name"]?.GetValue<string>();
                if (name is null || InternalFunctions is not { } functions)
                {
                    return Error("unknown operation");
                }

                var (found, result) = functions(name, args?["args"]);
                return found ? Value(result?.DeepClone()) : Error("unknown operation");
            default:
                return Error("unknown operation");
        }
    }

    private static string Value(JsonNode? value) => new JsonObject { ["value"] = value }.ToJsonString();

    private static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString();

    private void SetMenus(JsonArray? items)
    {
        var menus = new List<ContextMenuItem>();
        foreach (var item in items ?? [])
        {
            if (item is JsonObject o && o["id"]?.GetValue<string>() is { } id && menus.Count < 20)
            {
                var title = o["title"]?.GetValue<string>() ?? string.Empty;
                var contexts = (o["contexts"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? string.Empty).ToArray() ?? ["page"];
                menus.Add(new ContextMenuItem(_extension.Id, _extension.Manifest.Name, id, title.Length > 80 ? title[..80] : title, contexts));
            }
        }

        _menus = menus; // Called from the script, inside the gate.
        _ = Task.Run(() => MenusChanged?.Invoke(this, EventArgs.Empty));
    }

    private void StartFetch(JsonNode? args)
    {
        var id = args?["id"]?.GetValue<long>() ?? 0;
        var url = args?["url"]?.GetValue<string>();
        var method = args?["method"]?.GetValue<string>() ?? "GET";
        var body = args?["body"]?.GetValue<string>();
        var headers = args?["headers"] as JsonObject;
        var token = _stopped.Token;
        _ = Task.Run(async () =>
        {
            JsonObject result;
            try
            {
                result = await FetchAsync(url, method, headers, body, token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or FormatException)
            {
                result = new JsonObject { ["ok"] = false, ["error"] = "Failed to fetch" };
            }

            result["id"] = id;
            Dispatch("settle", result);
        }, CancellationToken.None);
    }

    private async Task<JsonObject> FetchAsync(string? url, string method, JsonObject? headers, string? body, CancellationToken cancellationToken)
    {
        if (_network is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new JsonObject { ["ok"] = false, ["error"] = "Failed to fetch" };
        }

        using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), uri);
        if (body is not null)
        {
            request.Content = new StringContent(body);
        }

        foreach (var (name, value) in headers ?? [])
        {
            // Never cookies or credentials from an extension; the tunnel client adds nothing either.
            if (name.Equals("cookie", StringComparison.OrdinalIgnoreCase) || name.Equals("authorization", StringComparison.OrdinalIgnoreCase)
                || name.Equals("host", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var text = value?.GetValue<string>() ?? string.Empty;
            if (!request.Headers.TryAddWithoutValidation(name, text))
            {
                request.Content?.Headers.TryAddWithoutValidation(name, text);
            }
        }

        var (response, decision) = await _network.SendAsync(_extension, request, cancellationToken);
        if (response is null)
        {
            return new JsonObject { ["ok"] = false, ["error"] = decision.Message ?? "Failed to fetch" };
        }

        using (response)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[_limits.MaxResponseBytes];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
            var headerObject = new JsonObject();
            foreach (var header in response.Headers.Concat(response.Content.Headers))
            {
                headerObject[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value);
            }

            return new JsonObject
            {
                ["ok"] = true,
                ["response"] = new JsonObject
                {
                    ["status"] = (int)response.StatusCode,
                    ["statusText"] = response.ReasonPhrase ?? string.Empty,
                    ["url"] = uri.AbsoluteUri,
                    ["headers"] = headerObject,
                    ["body"] = System.Text.Encoding.UTF8.GetString(buffer, 0, read),
                },
            };
        }
    }

    private void AddLog(string level, string text)
    {
        lock (_log)
        {
            _log.Enqueue(new BackgroundLogEntry(DateTimeOffset.UtcNow, level, text.Length > 2000 ? text[..2000] : text));
            while (_log.Count > MaxLogEntries)
            {
                _log.Dequeue();
            }
        }
    }

    internal static string ReadResource(string name)
    {
        var assembly = typeof(BackgroundHost).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".js." + name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
