using System.Text.Json;
using System.Text.RegularExpressions;
using Ciron.Extensions.Management;
using Ciron.Extensions.Manifest;

namespace Ciron.Extensions.Runtime;

public enum RuleAction
{
    None,
    Block,
    Redirect,
}

public sealed record RuleVerdict(RuleAction Action, Uri? RedirectTo = null, string? ExtensionId = null)
{
    public static RuleVerdict None { get; } = new(RuleAction.None);
}

/// <summary>
/// Static declarativeNetRequest rules of one extension (RF-EXT-07). They can only make Ciron
/// stricter: "block" stops a request, "redirect" sends a page to another https address the
/// extension has permission for, and "allow" only cancels the extension's own rules. Nothing here
/// can let through what the Shield blocks (CLAUDE.md rule 6).
/// </summary>
public sealed class DeclarativeRuleSet
{
    public const int MaxRules = 2000;

    private readonly List<Rule> _rules;

    private DeclarativeRuleSet(List<Rule> rules, int ignored)
    {
        _rules = rules;
        Ignored = ignored;
    }

    public int Count => _rules.Count;

    /// <summary>Rules that were not understood (unsupported condition or action) and do nothing.</summary>
    public int Ignored { get; }

    public static DeclarativeRuleSet Empty { get; } = new([], 0);

    /// <summary>All enabled rule files of an extension. Unreadable files count as no rules.</summary>
    public static DeclarativeRuleSet Load(InstalledExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        if (!extension.Manifest.Has("declarativeNetRequest"))
        {
            return Empty;
        }

        var rules = new List<Rule>();
        var ignored = 0;
        foreach (var resource in extension.Manifest.RuleResources.Where(r => r.Enabled))
        {
            if (extension.Text(resource.Path) is { } json && TryParse(json, extension.Manifest, out var parsed, out var skipped))
            {
                rules.AddRange(parsed.Take(MaxRules - rules.Count));
                ignored += skipped;
            }
        }

        rules.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        return new DeclarativeRuleSet(rules, ignored);
    }

    /// <summary>True when the text is a list of rules (even if some are ignored).</summary>
    public static bool IsValid(string json) => TryParse(json, null, out _, out _);

    public RuleVerdict Evaluate(Uri request, bool isMainFrame, Uri? page)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_rules.Count == 0 || request.Scheme != Uri.UriSchemeHttps)
        {
            return RuleVerdict.None;
        }

        var url = request.AbsoluteUri;
        var requestHost = request.IdnHost;
        var initiatorHost = isMainFrame ? null : page?.IdnHost;
        foreach (var rule in _rules) // Highest priority first; at equal priority allow wins over block over redirect.
        {
            if (!rule.Matches(url, requestHost, initiatorHost, isMainFrame))
            {
                continue;
            }

            var samePriority = _rules.Where(r => r.Priority == rule.Priority && r.Matches(url, requestHost, initiatorHost, isMainFrame)).ToList();
            if (samePriority.Any(r => r.Kind == RuleKind.Allow))
            {
                return RuleVerdict.None;
            }

            if (samePriority.Any(r => r.Kind == RuleKind.Block))
            {
                return new RuleVerdict(RuleAction.Block);
            }

            var redirect = samePriority.First(r => r.Kind == RuleKind.Redirect);

            // A redirect only makes sense for the page itself; for a resource it acts as a block.
            return isMainFrame && redirect.Target is { } target && target != request
                ? new RuleVerdict(RuleAction.Redirect, target)
                : new RuleVerdict(RuleAction.Block);
        }

        return RuleVerdict.None;
    }

    private static bool TryParse(string json, ExtensionManifest? manifest, out List<Rule> rules, out int ignored)
    {
        rules = [];
        ignored = 0;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (rules.Count >= MaxRules)
                {
                    break;
                }

                if (Rule.TryCreate(item, manifest) is { } rule)
                {
                    rules.Add(rule);
                }
                else
                {
                    ignored++;
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private enum RuleKind
    {
        Block,
        Allow,
        Redirect,
    }

    private sealed class Rule
    {
        private Regex? _filter;
        private string[] _requestDomains = [];
        private string[] _excludedRequestDomains = [];
        private string[] _initiatorDomains = [];
        private string[] _excludedInitiatorDomains = [];
        private bool _mainFrame;
        private bool _resources = true;

        public int Priority { get; private init; } = 1;

        public RuleKind Kind { get; private init; }

        public Uri? Target { get; private init; }

        public static Rule? TryCreate(JsonElement item, ExtensionManifest? manifest)
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.Object
                || !action.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("condition", out var condition) || condition.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            RuleKind kind;
            Uri? target = null;
            switch (type.GetString())
            {
                case "block":
                    kind = RuleKind.Block;
                    break;
                case "allow":
                    kind = RuleKind.Allow;
                    break;
                case "redirect":
                    kind = RuleKind.Redirect;
                    if (!action.TryGetProperty("redirect", out var redirect) || redirect.ValueKind != JsonValueKind.Object
                        || !redirect.TryGetProperty("url", out var to) || to.ValueKind != JsonValueKind.String
                        || !Uri.TryCreate(to.GetString(), UriKind.Absolute, out target) || target.Scheme != Uri.UriSchemeHttps)
                    {
                        return null;
                    }

                    // Only towards sites the extension declared: a redirect must not become a way out for data.
                    if (manifest is not null && !manifest.HostPermissions.Any(p => p.MatchesHost(target.IdnHost)))
                    {
                        return null;
                    }

                    break;
                default:
                    return null; // upgradeScheme (Ciron is https-only already), modifyHeaders, allowAllRequests...
            }

            var priority = item.TryGetProperty("priority", out var p) && p.TryGetInt32(out var value) && value > 0 ? value : 1;
            var rule = new Rule { Kind = kind, Target = target, Priority = priority };
            foreach (var property in condition.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "urlFilter" when property.Value.ValueKind == JsonValueKind.String:
                        if (FilterToRegex(property.Value.GetString()!) is not { } regex)
                        {
                            return null;
                        }

                        rule._filter = regex;
                        break;
                    case "requestDomains":
                        rule._requestDomains = Domains(property.Value);
                        break;
                    case "excludedRequestDomains":
                        rule._excludedRequestDomains = Domains(property.Value);
                        break;
                    case "initiatorDomains" or "domains":
                        rule._initiatorDomains = Domains(property.Value);
                        break;
                    case "excludedInitiatorDomains" or "excludedDomains":
                        rule._excludedInitiatorDomains = Domains(property.Value);
                        break;
                    case "resourceTypes":
                        var types = Domains(property.Value);
                        rule._mainFrame = types.Contains("main_frame");
                        rule._resources = types.Any(t => t != "main_frame");
                        break;
                    case "isUrlFilterCaseSensitive":
                        break;
                    default:
                        return null; // regexFilter, requestMethods, tabIds...: not in level 1.
                }
            }

            if (kind == RuleKind.Redirect && !condition.TryGetProperty("resourceTypes", out _))
            {
                rule._mainFrame = true;
            }

            return rule;
        }

        public bool Matches(string url, string requestHost, string? initiatorHost, bool isMainFrame)
        {
            if (isMainFrame ? !_mainFrame : !_resources)
            {
                return false;
            }

            if (_requestDomains.Length > 0 && !InDomains(requestHost, _requestDomains))
            {
                return false;
            }

            if (InDomains(requestHost, _excludedRequestDomains))
            {
                return false;
            }

            if (_initiatorDomains.Length > 0 && (initiatorHost is null || !InDomains(initiatorHost, _initiatorDomains)))
            {
                return false;
            }

            if (initiatorHost is not null && InDomains(initiatorHost, _excludedInitiatorDomains))
            {
                return false;
            }

            return _filter is null || _filter.IsMatch(url);
        }

        private static bool InDomains(string host, string[] domains)
        {
            foreach (var domain in domains)
            {
                if (host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string[] Domains(JsonElement value)
            => value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!.ToLowerInvariant())]
                : [];

        /// <summary>urlFilter syntax: "||" domain anchor, "|" start/end anchor, "*" wildcard, "^" separator.</summary>
        private static Regex? FilterToRegex(string filter)
        {
            if (filter.Length is 0 or > 500)
            {
                return null;
            }

            var pattern = new System.Text.StringBuilder();
            var index = 0;
            if (filter.StartsWith("||", StringComparison.Ordinal))
            {
                pattern.Append("^https://(?:[^/?#]*\\.)?");
                index = 2;
            }
            else if (filter[0] == '|')
            {
                pattern.Append('^');
                index = 1;
            }

            var end = filter.Length;
            var anchoredEnd = end > index && filter[end - 1] == '|';
            if (anchoredEnd)
            {
                end--;
            }

            for (; index < end; index++)
            {
                pattern.Append(filter[index] switch
                {
                    '*' => ".*",
                    '^' => "(?:[^A-Za-z0-9_.%-]|$)",
                    var c => Regex.Escape(c.ToString()),
                });
            }

            if (anchoredEnd)
            {
                pattern.Append('$');
            }

            try
            {
                // Linear-time engine: a rule can never make a request wait.
                return new Regex(pattern.ToString(), RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
