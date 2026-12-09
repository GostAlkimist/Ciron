using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Ciron.Core.Resources;

namespace Ciron.Core.Navigation;

/// <summary>
/// Reader mode (RF-NAV-07): the main text of an article, without ads or menus. A read-only script
/// collects the text of the page; Ciron then builds its own page from plain text only: no markup,
/// script, image or link of the site survives, and nothing is requested.
/// </summary>
public static class ReaderPage
{
    /// <summary>Less text than this is not an article.</summary>
    public const int MinimumTextLength = 280;

    private const int MaxBlocks = 3000;
    private const int MaxBlockLength = 20000;

    /// <summary>Returns {"title": string, "blocks": [{"t": "h"|"p"|"li"|"q"|"pre", "x": string}]}. It changes nothing in the page.</summary>
    public const string ExtractionScript = """
        (function () {
          var KEEP = 'h1,h2,h3,h4,p,li,blockquote,pre';
          var SKIP = 'nav,aside,footer,form,dialog,[role=navigation],[role=complementary],[role=banner],[role=contentinfo],[aria-hidden=true],[hidden]';
          function text(n) { return (n.textContent || '').replace(/\s+/g, ' ').trim(); }
          function length(root) {
            var total = 0, ps = root.querySelectorAll('p');
            for (var i = 0; i < ps.length; i++) { total += text(ps[i]).length; }
            return total;
          }
          var root = null, candidates = document.querySelectorAll('article,main,[role=main]');
          for (var i = 0; i < candidates.length; i++) {
            if (!root || length(candidates[i]) > length(root)) { root = candidates[i]; }
          }
          if (!root || length(root) < 280) {
            var scores = new Map(), ps = document.querySelectorAll('p');
            for (var j = 0; j < ps.length; j++) {
              var l = text(ps[j]).length, parent = ps[j].parentElement;
              if (l < 40 || !parent || ps[j].closest(SKIP)) { continue; }
              scores.set(parent, (scores.get(parent) || 0) + l);
            }
            var best = 0;
            scores.forEach(function (v, k) { if (v > best) { best = v; root = k; } });
          }
          var blocks = [];
          if (root) {
            var nodes = root.querySelectorAll(KEEP);
            for (var k = 0; k < nodes.length && blocks.length < 3000; k++) {
              var n = nodes[k];
              if (n.closest(SKIP) || n.querySelector(KEEP)) { continue; }
              var t = text(n);
              if (!t) { continue; }
              var tag = n.tagName.toLowerCase();
              blocks.push({
                t: tag.charAt(0) === 'h' ? 'h' : tag === 'li' ? 'li' : tag === 'blockquote' ? 'q' : tag === 'pre' ? 'pre' : 'p',
                x: t.slice(0, 20000)
              });
            }
          }
          var h1 = document.querySelector('h1');
          return { title: (h1 && text(h1)) || document.title || '', blocks: blocks };
        })()
        """;

    /// <summary>
    /// Builds the reader page from the script's JSON, or returns null when the page has no
    /// article-like text. The JSON comes from the site: every value is treated as plain text.
    /// </summary>
    public static string? Build(string? json, Uri source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        string title;
        var body = new StringBuilder();
        var textLength = 0;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            // Some engines hand the result over as a JSON string that contains the JSON.
            if (root.ValueKind == JsonValueKind.String)
            {
                return Build(root.GetString(), source);
            }

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("blocks", out var blocks) || blocks.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? string.Empty : string.Empty;
            var count = 0;
            var inList = false;
            foreach (var block in blocks.EnumerateArray())
            {
                if (++count > MaxBlocks || block.ValueKind != JsonValueKind.Object
                    || !block.TryGetProperty("x", out var x) || x.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var text = x.GetString() ?? string.Empty;
                if (text.Length == 0)
                {
                    continue;
                }

                text = text.Length > MaxBlockLength ? text[..MaxBlockLength] : text;
                var kind = block.TryGetProperty("t", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : "p";
                if (kind == "h" && text == title)
                {
                    continue; // The title is already at the top.
                }

                var tag = kind switch { "h" => "h2", "li" => "li", "q" => "blockquote", "pre" => "pre", _ => "p" };
                if ((tag == "li") != inList)
                {
                    body.Append(inList ? "</ul>" : "<ul>");
                    inList = !inList;
                }

                body.Append(CultureInfo.InvariantCulture, $"<{tag}>{WebUtility.HtmlEncode(text)}</{tag}>\n");
                if (tag is "p" or "li" or "blockquote")
                {
                    textLength += text.Length;
                }
            }

            if (inList)
            {
                body.Append("</ul>");
            }
        }
        catch (JsonException)
        {
            return null;
        }

        if (textLength < MinimumTextLength)
        {
            return null;
        }

        title = title.Length > 300 ? title[..300] : title;
        return $$"""
            <!DOCTYPE html>
            <html lang="{{WebUtility.HtmlEncode(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <meta name="referrer" content="no-referrer">
            <title>{{WebUtility.HtmlEncode(title)}}</title>
            <style>
              body { font-family: Georgia, serif; margin: 0 auto; padding: 24px 20px 64px; max-width: 42rem; background: #14101a; color: #ece8ef; line-height: 1.7; font-size: 1.1rem; }
              .bar { font-family: sans-serif; font-size: .8rem; color: #c9c9c9; border-bottom: 1px solid #4a3d47; padding-bottom: 8px; margin-bottom: 20px; word-break: break-all; }
              h1 { font-size: 1.6rem; line-height: 1.3; }
              h2 { font-size: 1.25rem; margin-top: 1.6em; }
              blockquote { border-left: 3px solid #FF1E50; margin: 1em 0; padding-left: 16px; color: #d8d2dc; }
              pre { white-space: pre-wrap; font-size: .9rem; background: #1f1826; padding: 12px; border-radius: 6px; }
            </style>
            </head>
            <body>
            <div class="bar">{{WebUtility.HtmlEncode(CoreStrings.Reader_Source)}} · {{WebUtility.HtmlEncode(source.IdnHost)}}</div>
            <h1>{{WebUtility.HtmlEncode(title)}}</h1>
            {{body}}
            </body>
            </html>
            """;
    }
}
