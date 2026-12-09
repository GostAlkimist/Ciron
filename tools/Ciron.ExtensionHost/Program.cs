using System.Text.Json;
using System.Text.Json.Nodes;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;

// ciron-ext pack <folder> <out.cxt>      Packs an extension folder (unsigned: developer mode only).
// ciron-ext check <folder>               Says whether Ciron would accept the extension, and why not.
// ciron-ext serve <folder>...            Runs the extensions and answers JSON lines on stdin/stdout.
if (args.Length >= 3 && args[0] == "pack")
{
    File.WriteAllBytes(args[2], CxtWriter.PackDirectory(args[1]));
    Console.WriteLine($"{args[2]}: unsigned package written");
    return 0;
}

var manager = new ExtensionManager(new InMemoryExtensionRepository(), TrustedKeyStore.Empty) { DeveloperMode = true };
if (args.Length == 2 && args[0] == "check")
{
    var review = manager.Review(CxtWriter.PackDirectory(args[1]));
    Console.WriteLine(review.CanInstall ? "OK" : "REJECTED: " + review.Problem);
    foreach (var permission in review.Permissions)
    {
        Console.WriteLine(" - " + permission);
    }

    return review.CanInstall ? 0 : 1;
}

if (args.Length < 2 || args[0] != "serve")
{
    Console.Error.WriteLine("usage: ciron-ext pack <folder> <out.cxt> | check <folder> | serve <folder>...");
    return 2;
}

var data = new InMemoryExtensionDataStore();
var gate = new ExtensionNetworkGate(() => null); // No tunnel here: every extension request is refused.
using var runtime = new ExtensionRuntime(manager, data, gate);
runtime.Start();
var names = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (var folder in args.Skip(1))
{
    var review = manager.Review(CxtWriter.PackDirectory(folder));
    var installed = manager.Install(review.Package.Manifest is null ? null : CxtWriter.PackDirectory(folder));
    if (installed is null)
    {
        Console.Error.WriteLine($"{folder}: {review.Problem}");
        return 1;
    }

    names[Path.GetFileName(Path.GetFullPath(folder))] = installed.Id;
}

string? line;
while ((line = Console.In.ReadLine()) is not null)
{
    JsonObject reply;
    try
    {
        var request = JsonNode.Parse(line)!.AsObject();
        reply = await HandleAsync(request);
        reply["seq"] = request["seq"]?.DeepClone();
    }
    catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
    {
        reply = new JsonObject { ["error"] = e.Message };
    }

    Console.Out.WriteLine(reply.ToJsonString());
    Console.Out.Flush();
}

return 0;

async Task<JsonObject> HandleAsync(JsonObject request)
{
    string Text(string name) => request[name]!.GetValue<string>();
    string? Optional(string name) => request[name]?.GetValue<string>();
    Uri? Page(string name) => Optional(name) is { } text ? new Uri(text) : null;
    switch (Text("cmd"))
    {
        case "extensions":
            return new JsonObject { ["ids"] = JsonSerializer.SerializeToNode(names) };
        case "scripts":
            return new JsonObject { ["scripts"] = JsonSerializer.SerializeToNode(runtime.DocumentStartScripts(Text("tab"))), ["bridge"] = ExtensionRuntime.BridgeName };
        case "message":
            return new JsonObject { ["reply"] = await runtime.HandleMessageAsync(Text("tab"), Optional("body"), Optional("origin"), request["main"]?.GetValue<bool>() ?? true) };
        case "check":
            var verdict = runtime.CheckRequest(new Uri(Text("url")), request["main"]?.GetValue<bool>() ?? false, Page("page"));
            return new JsonObject { ["action"] = verdict.Action.ToString(), ["to"] = verdict.RedirectTo?.AbsoluteUri };
        case "menus":
            var items = runtime.MenuItems(Page("page"), request["selection"]?.GetValue<bool>() ?? false);
            return new JsonObject { ["items"] = new JsonArray([.. items.Select(i => (JsonNode)new JsonObject { ["ext"] = i.ExtensionId, ["id"] = i.Id, ["title"] = i.Title })]) };
        case "click":
            var item = runtime.MenuItems(Page("page"), Optional("selection") is not null).First(i => i.ExtensionId == Text("ext") && i.Id == Text("id"));
            runtime.ClickMenu(item, Text("tab"), Page("page"), Optional("selection"));
            await Task.Delay(200); // The click is delivered in the background.
            return [];
        case "actions":
            var actions = runtime.Actions(Text("tab"), Page("page"));
            return new JsonObject { ["items"] = new JsonArray([.. actions.Select(a => (JsonNode)new JsonObject { ["ext"] = a.ExtensionId, ["title"] = a.Title, ["popup"] = a.HasPopup, ["activate"] = a.NeedsActivation })]) };
        case "popup":
            var popup = runtime.OpenPopup(Text("ext"), Text("tab"), Optional("openerTab"), Page("page"), Optional("title"));
            return new JsonObject { ["html"] = popup?.Html };
        case "forget":
            runtime.ForgetTab(Text("tab"));
            return [];
        case "access":
            manager.SetSiteAccess(Text("ext"), Enum.Parse<SiteAccessMode>(Text("mode")), [.. (request["sites"] as JsonArray ?? []).Select(s => s!.GetValue<string>())]);
            return [];
        case "activate":
            return new JsonObject { ["ok"] = runtime.Activate(Text("ext"), Text("tab"), Page("page")) };
        case "storage":
            return new JsonObject { ["data"] = JsonSerializer.SerializeToNode(data.Load(Text("ext"))) };
        case "suspensions":
            return new JsonObject { ["items"] = new JsonArray([.. runtime.Suspensions.Select(s => (JsonNode)new JsonObject { ["ext"] = s.ExtensionId, ["reason"] = s.Reason })]) };
        case "log":
            return new JsonObject { ["items"] = new JsonArray([.. runtime.LogOf(Text("ext")).Select(l => (JsonNode)(l.Level + ": " + l.Text))]) };
        default:
            return new JsonObject { ["error"] = "unknown command" };
    }
}
