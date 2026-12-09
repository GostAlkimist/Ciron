using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ciron.Extensions.Management;
using Ciron.Extensions.Manifest;

namespace Ciron.Extensions.Runtime;

/// <summary>
/// Builds the document-start scripts for the page side of extensions (RF-EXT-05). The browser
/// registers them after the Shield's uniform profile script, in this order: the page runtime, one
/// script per extension, and the clean-up that removes the hand-off before the page runs.
/// </summary>
public static partial class PageScripts
{
    private static readonly Lazy<string> PageRuntime = new(() => BackgroundHost.ReadResource("page.js"));

    /// <summary>The page runtime. Always registered, with or without extensions, so every page looks the same.</summary>
    public static string Runtime(string bridgeName, string handoff)
        => PageRuntime.Value.Replace("__BRIDGE__", bridgeName, StringComparison.Ordinal).Replace("__HANDOFF__", handoff, StringComparison.Ordinal);

    /// <summary>Registered last: nothing of the hand-off is left when the first page script runs.</summary>
    public static string Cleanup(string handoff) => $"try {{ delete window[{Literal(handoff)}]; }} catch (e) {{ }}";

    /// <summary>
    /// The content scripts of one extension, or null when it has none. <paramref name="onlyHosts"/>
    /// narrows where they run (site access chosen by the user); null means wherever the manifest says.
    /// </summary>
    public static string? ContentScripts(InstalledExtension extension, string token, string handoff, IReadOnlyList<string>? onlyHosts)
    {
        ArgumentNullException.ThrowIfNull(extension);
        if (extension.Manifest.ContentScripts.Count == 0)
        {
            return null;
        }

        var hosts = onlyHosts is null ? "null" : "[" + string.Join(",", onlyHosts.Select(h => Literal(h.ToLowerInvariant()))) + "]";
        var script = new StringBuilder();
        script.Append("(function(){var R=window[").Append(Literal(handoff)).Append("];if(!R){return;}");
        script.Append("var S=R.scope(R.api(R.connect(").Append(Literal(token)).Append("),").Append(Details(extension, popup: false)).Append("));\n");
        foreach (var entry in extension.Manifest.ContentScripts)
        {
            var patterns = string.Join(",", entry.Matches.Select(m => "new RegExp(" + Literal(m.ToRegexSource()) + ")"));
            script.Append("if(R.test([").Append(patterns).Append("],").Append(hosts).Append(")){");
            foreach (var css in entry.Css)
            {
                if (extension.Text(css) is { } text)
                {
                    script.Append("R.css(").Append(Literal(text)).Append(");");
                }
            }

            var code = string.Join("\n;\n", entry.Js.Select(extension.Text).OfType<string>());
            if (code.Length > 0)
            {
                var runAt = entry.RunAt switch
                {
                    RunAt.DocumentStart => "document_start",
                    RunAt.DocumentEnd => "document_end",
                    _ => "document_idle",
                };

                // Sloppy outer function (for `with`), strict inner one: free names resolve against
                // the extension's own scope, and `this` never leaks the real window.
                script.Append("R.when(").Append(Literal(runAt)).Append(",function(){with(S.names){(function(){\"use strict\";\n");
                script.Append(code);
                script.Append("\n;}).call(window);}});"); // `window` resolves to the extension's own window object here.
            }

            script.Append("}\n");
        }

        script.Append("})();");
        return script.ToString();
    }

    /// <summary>Gives a popup page its ciron/chrome objects. Only acts on Ciron's own local page.</summary>
    public static string PopupApi(InstalledExtension extension, string token, string handoff)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return "(function(){var R=window[" + Literal(handoff) + "];if(!R||location.href!=='about:blank'){return;}"
               + "var api=R.api(R.connect(" + Literal(token) + ")," + Details(extension, popup: true) + ");"
               + "Object.defineProperty(window,'ciron',{value:api});Object.defineProperty(window,'chrome',{value:api});})();";
    }

    /// <summary>
    /// The popup as one self-contained page: local scripts and styles inlined, and a policy that
    /// lets it load nothing from the network (RF-EXT-08). Null when the page is missing.
    /// </summary>
    public static string? PopupHtml(InstalledExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        if (extension.Manifest.PopupPage is not { } path || extension.Text(path) is not { } html)
        {
            return null;
        }

        var folder = path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : string.Empty;
        string? Local(string reference)
        {
            reference = reference.Trim();
            if (reference.Contains(':', StringComparison.Ordinal) || reference.StartsWith("//", StringComparison.Ordinal))
            {
                return null;
            }

            var full = reference.StartsWith('/') ? reference[1..] : folder + reference;
            return ManifestParser.IsSafePath(full) ? extension.Text(full) : null;
        }

        html = ScriptTag().Replace(html, m => Local(m.Groups["src"].Value) is { } js
            ? "<script>" + js.Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase) + "</script>"
            : string.Empty);
        html = StyleLink().Replace(html, m => Local(m.Groups["href"].Value) is { } css
            ? "<style>" + css.Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase) + "</style>"
            : string.Empty);

        const string Policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; "
                              + "style-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'\">"
                              + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">";
        var head = HeadTag().Match(html);
        return head.Success
            ? html.Insert(head.Index + head.Length, Policy)
            : "<!doctype html><html><head><meta charset=\"utf-8\">" + Policy + "</head>" + html + "</html>";
    }

    internal static string Literal(string text) => JsonSerializer.Serialize(text);

    private static string Details(InstalledExtension extension, bool popup)
    {
        var details = new JsonObject
        {
            ["id"] = extension.Id,
            ["manifest"] = new JsonObject
            {
                ["manifest_version"] = 3,
                ["name"] = extension.Manifest.Name,
                ["version"] = extension.Manifest.Version.ToString(),
                ["description"] = extension.Manifest.Description,
            },
        };
        if (popup)
        {
            details["popup"] = true;
        }

        return details.ToJsonString();
    }

    [GeneratedRegex("<script\\b[^>]*\\bsrc\\s*=\\s*[\"'](?<src>[^\"']+)[\"'][^>]*>\\s*</script\\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("<link\\b(?=[^>]*\\brel\\s*=\\s*[\"']?stylesheet)[^>]*\\bhref\\s*=\\s*[\"'](?<href>[^\"']+)[\"'][^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StyleLink();

    [GeneratedRegex("<head\\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HeadTag();
}
