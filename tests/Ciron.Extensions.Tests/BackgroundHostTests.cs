using System.Text.Json.Nodes;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
using Ciron.Tests.Fakes;

namespace Ciron.Extensions.Tests;

/// <summary>Background scripts in Jint with the level 1 API and limits (RF-EXT-06, RF-EXT-07).</summary>
public class BackgroundHostTests
{
    // Tight budget: only for the tests that deliberately trip a limit and expect suspension.
    private static readonly BackgroundLimits Fast = new() { EventTime = TimeSpan.FromMilliseconds(300), ResponseTime = TimeSpan.FromSeconds(2) };

    // Generous budget: for tests about behaviour (storage, quota, network, messages), so a slow or
    // loaded CI runner never suspends a script for CPU time and makes the test flake.
    private static readonly BackgroundLimits Relaxed = new() { EventTime = TimeSpan.FromSeconds(30), ResponseTime = TimeSpan.FromSeconds(30) };

    internal static InstalledExtension Install(string background, string permissions = "\"storage\"", string extra = "")
    {
        var manifest = "{ \"manifest_version\": 3, \"name\": \"Fondo\", \"version\": \"1.0.0\", \"ciron\": { \"min_version\": \"0.1\" },"
                       + $" \"permissions\": [{permissions}], \"background\": {{ \"service_worker\": \"background.js\" }}{extra} }}";
        var manager = new ExtensionManager(new InMemoryExtensionRepository(), TrustedKeyStore.Empty) { DeveloperMode = true };
        var installed = manager.Install(new CxtBuilder(manifest).File("background.js", background).BuildUnsigned());
        Assert.NotNull(installed);
        return installed;
    }

    private static BackgroundHost Host(string background, IExtensionDataStore? store = null, ExtensionNetworkGate? gate = null, string permissions = "\"storage\"", string extra = "", BackgroundLimits? limits = null)
    {
        var extension = Install(background, permissions, extra);
        return new BackgroundHost(extension, new ExtensionStorageArea(store ?? new InMemoryExtensionDataStore(), extension.Id), gate, limits ?? Relaxed);
    }

    private static JsonObject Sender => new() { ["url"] = "https://example.org/" };

    [Fact]
    public async Task Messages_reach_the_listener_and_the_answer_comes_back_in_the_three_styles()
    {
        using var sync = Host("ciron.runtime.onMessage.addListener(function (m, sender, respond) { respond({ echo: m.text, from: sender.url }); });");
        Assert.True(sync.Start());
        var answer = await sync.SendMessageAsync(new JsonObject { ["text"] = "hola" }, Sender, TestContext.Current.CancellationToken);
        Assert.Equal("hola", answer!["echo"]!.GetValue<string>());
        Assert.Equal("https://example.org/", answer["from"]!.GetValue<string>());

        using var promise = Host("chrome.runtime.onMessage.addListener(async (m) => { const s = await chrome.storage.local.get({ n: 1 }); return m.n + s.n; });");
        Assert.True(promise.Start());
        Assert.Equal(42, (await promise.SendMessageAsync(new JsonObject { ["n"] = 41 }, Sender, TestContext.Current.CancellationToken))!.GetValue<int>());

        using var later = Host("ciron.runtime.onMessage.addListener(function (m, s, respond) { ciron.storage.local.get('x').then(function () { respond('luego'); }); return true; });");
        Assert.True(later.Start());
        Assert.Equal("luego", (await later.SendMessageAsync(null, Sender, TestContext.Current.CancellationToken))!.GetValue<string>());

        using var silent = Host("ciron.runtime.onMessage.addListener(function () { });");
        Assert.True(silent.Start());
        Assert.Null(await silent.SendMessageAsync(new JsonObject(), Sender, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Storage_local_keeps_values_per_extension_with_promises_and_callbacks()
    {
        var store = new InMemoryExtensionDataStore();
        using var host = Host(
            """
            ciron.runtime.onMessage.addListener(function (m, s, respond) {
              if (m.op === 'save') { ciron.storage.local.set({ notes: m.notes, count: m.notes.length }, function () { respond('ok'); }); return true; }
              if (m.op === 'load') { return ciron.storage.local.get(['notes', 'missing']); }
              if (m.op === 'drop') { return ciron.storage.local.remove('count').then(function () { return ciron.storage.local.get(null); }); }
              if (m.op === 'clear') { return ciron.storage.local.clear().then(function () { return ciron.storage.local.get(); }); }
            });
            """,
            store);
        Assert.True(host.Start());
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal("ok", (await host.SendMessageAsync(JsonNode.Parse("""{"op":"save","notes":["a","b"]}"""), Sender, ct))!.GetValue<string>());
        Assert.Equal("""{"notes":["a","b"]}""", (await host.SendMessageAsync(JsonNode.Parse("""{"op":"load"}"""), Sender, ct))!.ToJsonString());
        Assert.Equal("2", store.Load(host.ExtensionId)["count"]);
        Assert.Empty(store.Load("otra")); // Each extension has its own area.
        Assert.Equal("""{"notes":["a","b"]}""", (await host.SendMessageAsync(JsonNode.Parse("""{"op":"drop"}"""), Sender, ct))!.ToJsonString());
        Assert.Equal("{}", (await host.SendMessageAsync(JsonNode.Parse("""{"op":"clear"}"""), Sender, ct))!.ToJsonString());
    }

    [Fact]
    public async Task Storage_refuses_to_go_over_the_quota()
    {
        using var host = Host(
            """
            ciron.runtime.onMessage.addListener(function (m) {
              var items = {};
              items['k' + m.n] = new Array(60001).join('0123456789');
              return ciron.storage.local.set(items).then(function () { return 'stored'; }, function (e) { return 'refused: ' + e.message; });
            });
            """);
        Assert.True(host.Start());
        var answers = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var answer = await host.SendMessageAsync(new JsonObject { ["n"] = i }, Sender, TestContext.Current.CancellationToken);
            Assert.True(answer is not null, host.SuspendedReason);
            answers.Add(answer.GetValue<string>());
        }

        Assert.Equal(8, answers.Count(a => a == "stored")); // 600 KB each, 5 MB in all.
        Assert.StartsWith("refused", answers[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Context_menus_are_registered_and_clicks_reach_the_script()
    {
        var store = new InMemoryExtensionDataStore();
        using var host = Host(
            """
            ciron.runtime.onInstalled.addListener(function (d) { ciron.storage.local.set({ reason: d.reason }); });
            ciron.contextMenus.create({ id: 'save', title: 'Guardar selección', contexts: ['selection'] });
            ciron.contextMenus.create({ id: 'page', title: 'Guardar página' });
            ciron.contextMenus.onClicked.addListener(function (info, tab) {
              ciron.storage.local.set({ last: info.menuItemId + '|' + (info.selectionText || '') + '|' + tab.url });
            });
            """,
            store,
            permissions: "\"storage\", \"contextMenus\"");
        Assert.True(host.Start("install"));

        Assert.Equal(["save", "page"], host.Menus.Select(m => m.Id));
        Assert.False(host.Menus[0].AppliesTo(hasSelection: false, hasLink: false));
        Assert.True(host.Menus[0].AppliesTo(hasSelection: true, hasLink: false));
        Assert.True(host.Menus[1].AppliesTo(hasSelection: false, hasLink: false));
        Assert.Equal("\"install\"", store.Load(host.ExtensionId)["reason"]);

        host.ClickMenu("save", "texto elegido", new Uri("https://example.org/a"), null);
        Assert.Equal("\"save|texto elegido|https://example.org/a\"", store.Load(host.ExtensionId)["last"]);
    }

    [Theory]
    [InlineData("while (true) { }", "time")]
    [InlineData("function f(n) { return f(n + 1) + 1; } f(0);", "recursion")]
    [InlineData("var a = []; while (true) { a.push(new Array(10000).join('x')); }", null)]
    public async Task A_script_that_exceeds_a_limit_at_load_is_suspended(string script, string? reason)
    {
        using var host = Host(script, limits: Fast);
        var suspended = new TaskCompletionSource<string>();
        host.Suspended += (_, r) => suspended.TrySetResult(r);

        Assert.False(host.Start());

        Assert.True(host.IsSuspended);
        Assert.False(host.IsRunning);
        if (reason is not null)
        {
            Assert.Equal(reason, host.SuspendedReason);
        }

        await suspended.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_endless_loop_in_a_listener_stops_and_suspends_the_extension()
    {
        // RF-EXT-06 acceptance: an infinite loop in background.js stops and the extension is suspended.
        using var host = Host("ciron.runtime.onMessage.addListener(function (m) { if (m.loop) { for (;;) { } } return Promise.resolve('bien'); });", limits: Fast);
        Assert.True(host.Start());
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("bien", (await host.SendMessageAsync(new JsonObject { ["loop"] = false }, Sender, ct))!.GetValue<string>());

        var started = DateTime.UtcNow;
        Assert.Null(await host.SendMessageAsync(new JsonObject { ["loop"] = true }, Sender, ct));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.True(host.IsSuspended);
        Assert.Equal("time", host.SuspendedReason);
        Assert.Null(await host.SendMessageAsync(new JsonObject { ["loop"] = false }, Sender, ct)); // Stays stopped.
        Assert.Empty(host.Menus);
    }

    [Fact]
    public async Task The_limit_is_per_event_not_for_the_whole_life_of_the_script()
    {
        using var host = Host("ciron.runtime.onMessage.addListener(function (m, s, respond) { var t = 0; for (var i = 0; i < 200000; i++) { t += i; } respond(t); });");
        Assert.True(host.Start());
        for (var i = 0; i < 40; i++)
        {
            Assert.NotNull(await host.SendMessageAsync(new JsonObject(), Sender, TestContext.Current.CancellationToken));
        }

        Assert.False(host.IsSuspended);
    }

    [Fact]
    public async Task The_script_cannot_reach_the_host_or_real_values()
    {
        // PV-15: no .NET, no eval, no host door, no real zone or language.
        using var host = Host(
            """
            ciron.runtime.onMessage.addListener(function (m, s, respond) {
              var out = {};
              out.host = typeof host + '|' + typeof __host + '|' + typeof importNamespace + '|' + typeof System + '|' + typeof require + '|' + typeof process;
              try { out.evaluated = eval('1+1'); } catch (e) { out.evaluated = 'blocked'; }
              try { out.constructed = new Function('return 1')(); } catch (e) { out.constructed = 'blocked'; }
              out.offset = new Date(2026, 0, 1).getTimezoneOffset();
              out.zone = typeof Intl === 'object' && Intl.DateTimeFormat ? Intl.DateTimeFormat().resolvedOptions().timeZone : 'UTC';
              out.frozen = Object.isFrozen(ciron) && Object.isFrozen(ciron.storage);
              try { ciron = null; } catch (e) { }
              try { chrome.storage = null; } catch (e) { }
              out.intact = typeof ciron.storage.local.get === 'function' && ciron === chrome;
              out.shield = Object.keys(ciron).join(',');
              respond(out);
            });
            """);
        Assert.True(host.Start());
        var answer = await host.SendMessageAsync(new JsonObject(), Sender, TestContext.Current.CancellationToken);

        Assert.Equal("undefined|undefined|undefined|undefined|undefined|undefined", answer!["host"]!.GetValue<string>());
        Assert.Equal("blocked", answer["evaluated"]!.ToString());
        Assert.Equal("blocked", answer["constructed"]!.ToString());
        Assert.Equal(0, answer["offset"]!.GetValue<int>());
        Assert.Equal("UTC", answer["zone"]!.GetValue<string>());
        Assert.True(answer["frozen"]!.GetValue<bool>());
        Assert.True(answer["intact"]!.GetValue<bool>());
        Assert.Equal("storage,runtime,contextMenus,declarativeNetRequest", answer["shield"]!.GetValue<string>());
    }

    [Fact]
    public async Task Fetch_goes_through_the_gate_blocked_without_permission_and_allowed_with_it()
    {
        const string Script =
            """
            ciron.runtime.onMessage.addListener(function (m) {
              return fetch(m.url).then(function (r) { return r.text().then(function (t) { return r.status + ':' + t; }); }, function (e) { return 'error:' + e.message; });
            });
            """;
        var sent = 0;
        using var client = new HttpClient(new StubHandler(() => sent++));
        var ct = TestContext.Current.CancellationToken;

        var gate = new ExtensionNetworkGate(() => client);
        using var without = Host(Script, gate: gate, extra: ", \"host_permissions\": [\"https://api.example.org/*\"]");
        Assert.True(without.Start());
        var refused = await without.SendMessageAsync(new JsonObject { ["url"] = "https://api.example.org/x" }, Sender, ct);
        Assert.StartsWith("error:", refused!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(0, sent);
        Assert.Single(gate.BlockedLog); // PV-14

        using var with = Host(Script, gate: gate, permissions: "\"network\"", extra: ", \"host_permissions\": [\"https://api.example.org/*\"]");
        Assert.True(with.Start());
        Assert.Equal("200:hola", (await with.SendMessageAsync(new JsonObject { ["url"] = "https://api.example.org/x" }, Sender, ct))!.GetValue<string>());
        Assert.Equal(1, sent);
        Assert.StartsWith("error:", (await with.SendMessageAsync(new JsonObject { ["url"] = "https://otro.example.com/x" }, Sender, ct))!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(1, sent);
    }

    [Fact]
    public void A_script_error_is_logged_and_does_not_suspend()
    {
        using var host = Host("console.log('hola', { a: 1 }); ciron.contextMenus.create({ id: 'a', title: 'A' }); throw new Error('roto');", permissions: "\"contextMenus\"");
        Assert.True(host.Start());
        Assert.False(host.IsSuspended);
        Assert.Contains(host.Log, l => l.Level == "log" && l.Text == "hola {\"a\":1}");
        Assert.Contains(host.Log, l => l.Level == "error" && l.Text.Contains("roto", StringComparison.Ordinal));
        Assert.Single(host.Menus);
    }

    private sealed class StubHandler(Action onSend) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onSend();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("hola") });
        }
    }
}
