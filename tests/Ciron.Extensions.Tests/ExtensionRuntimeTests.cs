using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ciron.Extensions.Management;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
using Ciron.Tests.Fakes;

namespace Ciron.Extensions.Tests;

/// <summary>The runtime that joins manager, background scripts, page scripts, rules and messages (RF-EXT-05..07).</summary>
public sealed class ExtensionRuntimeTests : IDisposable
{
    private static readonly BackgroundLimits Fast = new() { EventTime = TimeSpan.FromMilliseconds(300), ResponseTime = TimeSpan.FromSeconds(2) };

    private readonly ExtensionManager _manager = new(new InMemoryExtensionRepository(), TrustedKeyStore.Empty) { DeveloperMode = true };
    private readonly InMemoryExtensionDataStore _data = new();
    private readonly ExtensionRuntime _runtime;

    public ExtensionRuntimeTests()
    {
        _runtime = new ExtensionRuntime(_manager, _data, null, Fast);
        _runtime.Start();
    }

    public void Dispose() => _runtime.Dispose();

    private static string Manifest(string name, string extra)
        => $"{{ \"manifest_version\": 3, \"name\": \"{name}\", \"version\": \"1.0.0\", \"ciron\": {{ \"min_version\": \"0.1\" }}, {extra} }}";

    private InstalledExtension Install(string name, string extra, params (string Path, string Content)[] files)
    {
        var builder = new CxtBuilder(Manifest(name, extra));
        foreach (var (path, content) in files)
        {
            builder.File(path, content);
        }

        var package = builder.BuildUnsigned();
        var review = _manager.Review(package);
        Assert.True(review.CanInstall, review.Problem);
        return _manager.Install(package)!;
    }

    private InstalledExtension InstallContent(string name = "Contenido", string permissions = "\"storage\"")
        => Install(
            name,
            $"\"permissions\": [{permissions}], \"host_permissions\": [\"https://*.example.org/*\"], \"background\": {{ \"service_worker\": \"bg.js\" }},"
            + " \"content_scripts\": [{ \"matches\": [\"https://www.example.org/a/*\"], \"js\": [\"c.js\"], \"css\": [\"c.css\"], \"run_at\": \"document_start\" }]",
            ("c.js", "var marca = 'contenido-uno';"),
            ("c.css", "body { color: red; }"),
            ("bg.js", "ciron.runtime.onMessage.addListener(function (m, sender, respond) { respond({ eco: m, de: sender.origin }); });"));

    private static string TokenOf(IReadOnlyList<string> scripts, string name)
        => Regex.Match(scripts.Single(s => s.Contains(name, StringComparison.Ordinal)), "R\\.connect\\(\"([0-9a-f]+)\"\\)").Groups[1].Value;

    private async Task<JsonNode> Ask(string token, string op, string? args, string origin = "https://www.example.org", string tab = "t1", bool main = true)
    {
        var body = $"{{\"t\":\"{token}\",\"id\":7,\"op\":\"{op}\",\"a\":{args ?? "null"}}}";
        var reply = await _runtime.HandleMessageAsync(tab, body, origin, main, TestContext.Current.CancellationToken);
        Assert.NotNull(reply);
        var node = JsonNode.Parse(reply)!;
        Assert.Equal(7, node["id"]!.GetValue<int>());
        return node;
    }

    [Fact]
    public void A_content_script_active_on_the_page_is_reported_for_the_fingerprint_warning_RF_ESC_20()
    {
        // No extension changing the page: nothing to warn about.
        Assert.Empty(_runtime.ContentScriptExtensions("t1"));

        InstallContent("Modifica DOM");

        // A page it matches: the extension is reported (its content script runs there).
        Assert.Equal(["Modifica DOM"], _runtime.ContentScriptExtensions("t1"));
    }

    [Fact]
    public void Page_scripts_are_runtime_first_extensions_next_cleanup_last_even_without_extensions()
    {
        var empty = _runtime.DocumentStartScripts("t1");
        Assert.Equal(2, empty.Count);
        Assert.Contains(ExtensionRuntime.BridgeName, empty[0], StringComparison.Ordinal);
        Assert.StartsWith("try { delete window[", empty[1], StringComparison.Ordinal);

        InstallContent();
        var scripts = _runtime.DocumentStartScripts("t1");
        Assert.Equal(3, scripts.Count);
        Assert.Equal(empty[0], scripts[0]);
        Assert.Equal(empty[1], scripts[2]);
        Assert.Contains("contenido-uno", scripts[1], StringComparison.Ordinal);
        Assert.Contains("\"use strict\"", scripts[1], StringComparison.Ordinal);
        Assert.Contains("document_start", scripts[1], StringComparison.Ordinal);
        Assert.Contains("body { color: red; }", scripts[1], StringComparison.Ordinal);
        Assert.Contains("^https://www\\\\.example\\\\.org", scripts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Disabled_and_restricted_extensions_inject_only_where_the_user_allows()
    {
        var extension = InstallContent();
        _manager.SetEnabled(extension.Id, false);
        Assert.Equal(2, _runtime.DocumentStartScripts("t1").Count);

        _manager.SetEnabled(extension.Id, true);
        _manager.SetSiteAccess(extension.Id, SiteAccessMode.SelectedSites, ["www.example.org"]);
        Assert.Contains("[\"www.example.org\"]", _runtime.DocumentStartScripts("t1")[1], StringComparison.Ordinal);

        _manager.SetSiteAccess(extension.Id, SiteAccessMode.OnClick, []);
        Assert.Equal(2, _runtime.DocumentStartScripts("t1").Count); // RF-EXT-04: only when the user activates it.
        var page = new Uri("https://www.example.org/a/1");
        Assert.True(Assert.Single(_runtime.Actions("t1", page)).NeedsActivation);
        Assert.False(_runtime.Activate(extension.Id, "t1", new Uri("https://otro.example.com/")));
        Assert.True(_runtime.Activate(extension.Id, "t1", page));
        Assert.Contains("[\"www.example.org\"]", _runtime.DocumentStartScripts("t1")[1], StringComparison.Ordinal);
        Assert.Equal(2, _runtime.DocumentStartScripts("t2").Count); // Another tab was not activated.
        Assert.Empty(_runtime.Actions("t1", page));

        _runtime.ForgetTab("t1");
        Assert.Equal(2, _runtime.DocumentStartScripts("t1").Count);
    }

    [Fact]
    public async Task Every_page_message_is_checked_token_frame_origin_and_permission()
    {
        InstallContent();
        var token = TokenOf(_runtime.DocumentStartScripts("t1"), "Contenido");

        Assert.True((await Ask(token, "storage.set", "{\"a\":1}"))["ok"]!.GetValue<bool>());
        Assert.Equal("{\"a\":1}", (await Ask(token, "storage.get", null))["v"]!.ToJsonString());
        var answer = await Ask(token, "runtime.sendMessage", "\"hola\"");
        Assert.Equal("hola", answer["v"]!["eco"]!.GetValue<string>());
        Assert.Equal("https://www.example.org", answer["v"]!["de"]!.GetValue<string>());

        Assert.Equal("not allowed", (await Ask("00ff", "storage.get", null))["e"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "https://otro.example.com"))["e"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "http://www.example.org"))["e"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "null"))["e"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, main: false))["e"]!.GetValue<string>());
        Assert.Equal("unknown operation", (await Ask(token, "shield.disable", null))["e"]!.GetValue<string>());
        Assert.Equal("unknown operation", (await Ask(token, "runtime.getPageInfo", null))["e"]!.GetValue<string>()); // Popups only.

        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await _runtime.HandleMessageAsync("t1", "no json", "https://www.example.org", true, ct));
        Assert.Null(await _runtime.HandleMessageAsync("t1", new string('x', ExtensionRuntime.MaxMessageBytes + 1), "https://www.example.org", true, ct));
        Assert.Null(await _runtime.HandleMessageAsync("t1", "{\"t\":1}", "https://www.example.org", true, ct));
    }

    [Fact]
    public async Task Storage_needs_the_permission_and_a_disabled_extension_loses_its_token()
    {
        var extension = InstallContent(permissions: string.Empty);
        var token = TokenOf(_runtime.DocumentStartScripts("t1"), "Contenido");
        Assert.Equal("storage permission is missing", (await Ask(token, "storage.get", null))["e"]!.GetValue<string>());

        _manager.SetEnabled(extension.Id, false);
        Assert.Equal("not allowed", (await Ask(token, "runtime.sendMessage", "1"))["e"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_popup_speaks_only_from_its_tab_and_learns_the_page_only_if_it_may_act_there()
    {
        var extension = Install(
            "Panel",
            "\"permissions\": [\"storage\"], \"host_permissions\": [\"https://www.example.org/*\"], \"action\": { \"default_title\": \"Mi panel\", \"default_popup\": \"ui/p.html\" }",
            ("ui/p.html", "<html><head><link rel=\"stylesheet\" href=\"p.css\"><script src=\"https://cdn.example.com/x.js\"></script></head><body><script src=\"p.js\"></script></body></html>"),
            ("ui/p.css", "body { margin: 0 }"),
            ("ui/p.js", "document.title = '</script>';"));

        var action = Assert.Single(_runtime.Actions("t1", new Uri("https://www.example.org/")));
        Assert.True(action.HasPopup);
        Assert.Equal("Mi panel", action.Title);

        var popup = _runtime.OpenPopup(extension.Id, "p1", "t1", new Uri("https://www.example.org/x"), "Título");
        Assert.NotNull(popup);
        Assert.Contains("Content-Security-Policy", popup.Html, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", popup.Html, StringComparison.Ordinal);
        Assert.Contains("<style>body { margin: 0 }</style>", popup.Html, StringComparison.Ordinal);
        Assert.Contains("<script>document.title = '<\\/script>';</script>", popup.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("cdn.example.com", popup.Html, StringComparison.Ordinal); // Nothing from the network.
        Assert.True(_runtime.IsPopupTab("p1"));

        var scripts = _runtime.DocumentStartScripts("p1");
        Assert.Equal(3, scripts.Count);
        Assert.Contains("location.href!=='about:blank'", scripts[1], StringComparison.Ordinal);
        var token = Regex.Match(scripts[1], "R\\.connect\\(\"([0-9a-f]+)\"\\)").Groups[1].Value;

        Assert.True((await Ask(token, "storage.set", "{\"k\":true}", origin: "null", tab: "p1"))["ok"]!.GetValue<bool>());
        Assert.Equal("www.example.org", (await Ask(token, "runtime.getPageInfo", null, origin: "null", tab: "p1"))["v"]!["host"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "null", tab: "t1"))["e"]!.GetValue<string>());
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "https://www.example.org", tab: "p1"))["e"]!.GetValue<string>());

        // Opened from a page it has no permission for: it learns nothing about that page.
        _runtime.OpenPopup(extension.Id, "p2", "t1", new Uri("https://otro.example.com/secreto"), "Secreto");
        var second = Regex.Match(_runtime.DocumentStartScripts("p2")[1], "R\\.connect\\(\"([0-9a-f]+)\"\\)").Groups[1].Value;
        Assert.Null((await Ask(second, "runtime.getPageInfo", null, origin: "null", tab: "p2"))["v"]);

        _runtime.ForgetTab("p1", closed: false); // The user typed an address in that tab.
        Assert.False(_runtime.IsPopupTab("p1"));
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null, origin: "null", tab: "p1"))["e"]!.GetValue<string>());
    }

    [Fact]
    public void Rules_block_and_redirect_but_cannot_do_more_than_that()
    {
        Install(
            "Reglas",
            "\"permissions\": [\"declarativeNetRequest\"], \"host_permissions\": [\"https://viejo.example.org/*\", \"https://nuevo.example.org/*\"],"
            + " \"declarative_net_request\": { \"rule_resources\": [{ \"id\": \"r\", \"enabled\": true, \"path\": \"r.json\" }, { \"id\": \"off\", \"enabled\": false, \"path\": \"off.json\" }] }",
            ("r.json", """
                [
                  { "id": 1, "action": { "type": "block" }, "condition": { "urlFilter": "||ads.example.com^" } },
                  { "id": 2, "priority": 2, "action": { "type": "allow" }, "condition": { "urlFilter": "||ads.example.com/permitido/" } },
                  { "id": 3, "action": { "type": "block" }, "condition": { "requestDomains": ["rastreo.example.net"], "initiatorDomains": ["tienda.example.org"] } },
                  { "id": 4, "action": { "type": "redirect", "redirect": { "url": "https://nuevo.example.org/" } }, "condition": { "urlFilter": "|https://viejo.example.org/|" } },
                  { "id": 5, "action": { "type": "redirect", "redirect": { "url": "https://fuera.example.com/" } }, "condition": { "urlFilter": "||viejo.example.org/fuga" } },
                  { "id": 6, "action": { "type": "redirect", "redirect": { "url": "http://nuevo.example.org/" } }, "condition": { "urlFilter": "||viejo.example.org/claro" } },
                  { "id": 7, "action": { "type": "modifyHeaders" }, "condition": { "urlFilter": "*" } },
                  { "id": 8, "action": { "type": "block" }, "condition": { "regexFilter": ".*" } },
                  { "id": 9, "action": { "type": "block" }, "condition": { "urlFilter": "/pagina-prohibida", "resourceTypes": ["main_frame"] } }
                ]
                """),
            ("off.json", "[{ \"id\": 1, \"action\": { \"type\": \"block\" }, \"condition\": { \"urlFilter\": \"*\" } }]"));

        var page = new Uri("https://tienda.example.org/");
        RuleAction Check(string url, bool main = false, Uri? from = null) => _runtime.CheckRequest(new Uri(url), main, from ?? page).Action;

        Assert.Equal(RuleAction.Block, Check("https://ads.example.com/banner.js"));
        Assert.Equal(RuleAction.Block, Check("https://cdn.ads.example.com/banner.js"));
        Assert.Equal(RuleAction.None, Check("https://ads.example.com.evil.net/banner.js"));
        Assert.Equal(RuleAction.None, Check("https://ads.example.com/permitido/x.js")); // Its own allow rule wins over its own block.
        Assert.Equal(RuleAction.Block, Check("https://rastreo.example.net/p.gif"));
        Assert.Equal(RuleAction.None, Check("https://rastreo.example.net/p.gif", from: new Uri("https://otra.example.org/")));
        Assert.Equal(RuleAction.None, Check("https://ads.example.com/", main: true)); // Resource rules do not stop page loads.
        Assert.Equal(RuleAction.Block, Check("https://sitio.example.org/pagina-prohibida", main: true));
        Assert.Equal(RuleAction.None, Check("https://sitio.example.org/pagina-prohibida"));

        var redirect = _runtime.CheckRequest(new Uri("https://viejo.example.org/"), true, null);
        Assert.Equal(RuleAction.Redirect, redirect.Action);
        Assert.Equal(new Uri("https://nuevo.example.org/"), redirect.RedirectTo);
        Assert.Equal(RuleAction.None, Check("https://viejo.example.org/fuga", main: true)); // Not towards a site it did not declare.
        Assert.Equal(RuleAction.None, Check("https://viejo.example.org/claro", main: true)); // Never to http.
        Assert.Equal(RuleAction.None, Check("https://cualquiera.example.org/x.js")); // Unsupported and disabled rules do nothing.

        // The verdict type itself has no way to say "let through what Ciron blocks".
        Assert.Equal(["None", "Block", "Redirect"], Enum.GetNames<RuleAction>());
    }

    [Fact]
    public async Task A_looping_background_script_is_suspended_disabled_and_reported()
    {
        var extension = Install(
            "Bucle",
            "\"permissions\": [], \"host_permissions\": [\"https://www.example.org/*\"], \"background\": { \"service_worker\": \"bg.js\" },"
            + " \"content_scripts\": [{ \"matches\": [\"https://www.example.org/*\"], \"js\": [\"c.js\"] }]",
            ("bg.js", "ciron.runtime.onMessage.addListener(function () { for (;;) { } });"),
            ("c.js", "1;"));
        var reported = new TaskCompletionSource<ExtensionSuspension>();
        _runtime.Suspended += (_, s) => reported.TrySetResult(s);
        var token = TokenOf(_runtime.DocumentStartScripts("t1"), "Bucle");

        var answer = await Ask(token, "runtime.sendMessage", "1");

        Assert.Null(answer["v"]);
        var suspension = await reported.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(extension.Id, suspension.ExtensionId);
        Assert.Equal("time", suspension.Reason);
        Assert.False(_manager.Find(extension.Id)!.Enabled);
        Assert.Equal(2, _runtime.DocumentStartScripts("t1").Count);
        Assert.Single(_runtime.Suspensions);

        _manager.SetEnabled(extension.Id, true); // The user gives it another chance.
        Assert.Empty(_runtime.Suspensions);
        Assert.Equal(3, _runtime.DocumentStartScripts("t1").Count);
    }

    [Fact]
    public async Task Uninstalling_takes_the_data_and_an_update_restarts_the_script()
    {
        var extension = InstallContent();
        var token = TokenOf(_runtime.DocumentStartScripts("t1"), "Contenido");
        await Ask(token, "storage.set", "{\"a\":1}");
        Assert.Single(_data.Load(extension.Id));

        var updated = new CxtBuilder(Manifest("Contenido", "\"permissions\": [\"storage\"], \"host_permissions\": [\"https://*.example.org/*\"], \"background\": { \"service_worker\": \"bg.js\" }"))
            .File("bg.js", "ciron.runtime.onMessage.addListener(function (m, s, respond) { respond('version nueva'); });")
            .BuildUnsigned();
        Assert.Equal(extension.Id, _manager.Install(updated)!.Id);
        Assert.Equal("not allowed", (await Ask(token, "storage.get", null))["e"]!.GetValue<string>()); // Old token is gone.
        Assert.Single(_data.Load(extension.Id)); // An update keeps the data.

        _manager.Uninstall(extension.Id);
        Assert.Empty(_data.Load(extension.Id));
        Assert.Equal(2, _runtime.DocumentStartScripts("t1").Count);
    }

    [Fact]
    public void Menus_come_from_running_extensions_with_the_permission_and_private_pages_stay_private()
    {
        var extension = Install(
            "Menú",
            "\"permissions\": [\"contextMenus\", \"storage\"], \"host_permissions\": [\"https://www.example.org/*\"], \"background\": { \"service_worker\": \"bg.js\" }",
            ("bg.js", """
                ciron.contextMenus.create({ id: 'a', title: 'Con selección', contexts: ['selection'] });
                ciron.contextMenus.create({ id: 'b', title: 'Siempre' });
                ciron.contextMenus.onClicked.addListener(function (info) { ciron.storage.local.set({ visto: [info.menuItemId, info.pageUrl || null, info.selectionText || null] }); });
                """));
        Install(
            "Sin permiso",
            "\"permissions\": [], \"background\": { \"service_worker\": \"bg.js\" }",
            ("bg.js", "ciron.contextMenus.create({ id: 'x', title: 'No debería verse' });"));

        Assert.Equal(["Siempre"], _runtime.MenuItems(new Uri("https://www.example.org/"), hasSelection: false).Select(m => m.Title));
        var items = _runtime.MenuItems(new Uri("https://www.example.org/"), hasSelection: true);
        Assert.Equal(["Con selección", "Siempre"], items.Select(m => m.Title));

        _runtime.ClickMenu(items[0], "t1", new Uri("https://www.example.org/p"), "elegido");
        SpinWait.SpinUntil(() => _data.Load(extension.Id).ContainsKey("visto"), TimeSpan.FromSeconds(5));
        Assert.Equal("[\"a\",\"https://www.example.org/p\",\"elegido\"]", _data.Load(extension.Id)["visto"]);

        // On a page the extension has no permission for, it only learns that its entry was chosen.
        _data.Clear(extension.Id);
        _runtime.ClickMenu(items[1], "t1", new Uri("https://banco.example.com/cuenta"), "saldo secreto");
        SpinWait.SpinUntil(() => _data.Load(extension.Id).ContainsKey("visto"), TimeSpan.FromSeconds(5));
        Assert.Equal("[\"b\",null,null]", _data.Load(extension.Id)["visto"]);
    }

    [Theory]
    [InlineData("c.js", "var a = ;", "c.js")]
    [InlineData("c.js", "}).call(window);}}); window.top.fuga = 1; R.when('x',function(){with(S.names){(function(){", "c.js")] // Tries to break out of its scope.
    [InlineData("c.js", "with (window) { fuga = 1; }", "c.js")] // Not valid in strict mode.
    [InlineData("bg.js", "function (", "bg.js")]
    [InlineData("r.json", "{ \"id\": 1 }", "r.json")]
    public void A_package_whose_scripts_or_rules_cannot_be_loaded_is_not_installable(string file, string content, string named)
    {
        var files = new Dictionary<string, string> { ["c.js"] = "1;", ["bg.js"] = "1;", ["r.json"] = "[]", [file] = content };
        var builder = new CxtBuilder(Manifest(
            "Rota",
            "\"permissions\": [\"declarativeNetRequest\"], \"host_permissions\": [\"https://www.example.org/*\"], \"background\": { \"service_worker\": \"bg.js\" },"
            + " \"content_scripts\": [{ \"matches\": [\"https://www.example.org/*\"], \"js\": [\"c.js\"] }],"
            + " \"declarative_net_request\": { \"rule_resources\": [{ \"id\": \"r\", \"enabled\": true, \"path\": \"r.json\" }] }"));
        foreach (var (path, text) in files)
        {
            builder.File(path, text);
        }

        var review = _manager.Review(builder.BuildUnsigned());

        Assert.False(review.CanInstall);
        Assert.Contains(named, review.Problem, StringComparison.Ordinal);
        Assert.Null(_manager.Install(builder.BuildUnsigned()));
    }

    [Theory]
    [InlineData("lectura-plus", "Lectura plus", true, false)]
    [InlineData("notas", "Notas", true, true)]
    [InlineData("sin-avisos-cookies", "Sin avisos de cookies", false, false)]
    [InlineData("traductor-prueba", "Traductor local de prueba", false, true)]
    [InlineData("tema-sitio", "Tema de sitio", true, false)]
    public void The_sample_extensions_install_and_start(string folder, string name, bool popup, bool background)
    {
        var directory = Path.Combine(RepositoryRoot(), "samples", "extensions", folder);
        var package = CxtWriter.PackDirectory(directory);

        var review = _manager.Review(package);
        Assert.True(review.CanInstall, review.Problem);
        Assert.True(review.NeedsDeveloperMode); // Samples are unsigned.
        Assert.NotEmpty(review.Permissions);
        var installed = _manager.Install(package)!;

        Assert.Equal(name, installed.Manifest.Name);
        Assert.Equal(popup, installed.Manifest.PopupPage is not null);
        Assert.Equal(background, installed.Manifest.BackgroundScript is not null);
        Assert.DoesNotContain("network", installed.Manifest.Permissions); // None of them needs the network.
        Assert.Empty(_runtime.Suspensions);
        if (background)
        {
            Assert.DoesNotContain(_runtime.LogOf(installed.Id), l => l.Level == "error");
        }

        if (popup)
        {
            Assert.NotNull(_runtime.OpenPopup(installed.Id, "p", null, null, null));
        }
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Ciron.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Ciron.sln not found above the test folder.");
    }
}
