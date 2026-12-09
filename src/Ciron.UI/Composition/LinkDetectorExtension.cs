using System.Text.Json.Nodes;
using Ciron.Core;
using Ciron.Extensions.Runtime;
using Ciron.Shield.Qr;
using Ciron.UI.Resources;
using Ciron.UI.ViewModels;

namespace Ciron.UI.Composition;

/// <summary>
/// The link and QR detector as an extension that is part of Ciron (RF-QR-06): it is loaded through
/// the extension system and can be turned off like any other. The facts about a link come from
/// <see cref="LinkAnalyzer"/> through the internal <c>ciron.links</c> API; the extension decides the
/// verdict. Whatever it answers, the address that can be opened is always the one Ciron itself
/// cleaned, and something that is not a web address can never be opened.
/// </summary>
public static class LinkDetectorExtension
{
    public const string Id = "ciron-detector-enlaces";

    public const string Permission = "linkAnalysis";

    public static void Connect(ExtensionServices services, BrowserSession session)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(session);
        if (services.Runtime is not { } runtime)
        {
            return;
        }

        runtime.RegisterInternalFunction(Permission, "links.inspect", args => Facts(session.Links.Inspect(args?.GetValue<string>())));
        var package = EmbeddedExtensions.Load("ciron.builtin/").Single(e => e.Folder == "detector-enlaces").Package;
        services.Manager.AddBuiltIn(Id, package);
        session.LinkDetector = content => Check(runtime, session.Links, content);
    }

    /// <summary>Asks the detector extension; if it is off or gives no usable answer, says so instead of guessing.</summary>
    public static LinkVerdict Check(ExtensionRuntime runtime, LinkAnalyzer analyzer, string? content)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(analyzer);
        var facts = analyzer.Inspect(content);

        // The detector answers within the call (its listener is synchronous); Ciron never waits on it.
        var asked = runtime.RaiseInternalAsync(Id, "links.onCheck", new JsonObject { ["text"] = facts.Original });
        var answer = asked.IsCompletedSuccessfully ? asked.Result as JsonObject : null;
        if (answer is null || ParseLevel(answer["level"]) is not { } level)
        {
            return new LinkVerdict(
                LinkVerdictLevel.Suspicious,
                facts.CleanUri,
                [new LinkReason(LinkFinding.NotAnalyzed, LinkVerdictLevel.Suspicious, Strings.Link_NotAnalyzed)],
                facts.Original);
        }

        var reasons = new List<LinkReason>();
        foreach (var item in answer["reasons"] as JsonArray ?? [])
        {
            // Only findings Ciron itself made, with Ciron's own wording; the extension sets their level.
            if (item is JsonObject reason
                && Enum.TryParse<LinkFinding>(reason["finding"]?.GetValue<string>(), out var finding)
                && facts.Findings.FirstOrDefault(f => f.Finding == finding) is { } found)
            {
                reasons.Add(found with { Level = ParseLevel(reason["level"]) ?? found.Level });
            }
        }

        return new LinkVerdict(level, level == LinkVerdictLevel.Dangerous ? null : facts.CleanUri, reasons, facts.Original);
    }

    private static LinkVerdictLevel? ParseLevel(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text switch
            {
                "safe" => LinkVerdictLevel.Safe,
                "suspicious" => LinkVerdictLevel.Suspicious,
                "dangerous" => LinkVerdictLevel.Dangerous,
                _ => null,
            }
            : null;

    private static JsonObject Facts(LinkInspection inspection) => new()
    {
        ["original"] = inspection.Original,
        ["cleanUrl"] = inspection.CleanUri?.AbsoluteUri,
        ["host"] = inspection.CleanUri?.IdnHost,
        ["findings"] = new JsonArray([.. inspection.Findings.Select(f => (JsonNode)new JsonObject { ["id"] = f.Finding.ToString(), ["message"] = f.Message })]),
    };
}
