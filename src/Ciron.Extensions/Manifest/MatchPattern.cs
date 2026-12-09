namespace Ciron.Extensions.Manifest;

/// <summary>
/// A WebExtensions match pattern: "https://*.example.org/*", "*://example.org/ruta/*" or
/// "&lt;all_urls&gt;". Only web schemes exist for Ciron's extensions; since Ciron never loads
/// plain http, a pattern only ever matches https pages.
/// </summary>
public sealed class MatchPattern
{
    public const string AllUrls = "<all_urls>";

    private readonly string? _host;       // null = any host
    private readonly bool _subdomains;
    private readonly string _path;        // with '*' wildcards

    private MatchPattern(string text, string? host, bool subdomains, string path)
    {
        Text = text;
        _host = host;
        _subdomains = subdomains;
        _path = path;
    }

    public string Text { get; }

    /// <summary>True for "&lt;all_urls&gt;" and for patterns whose host is "*".</summary>
    public bool MatchesEveryHost => _host is null;

    /// <summary>The host as shown to the user ("*.example.org"), or "*".</summary>
    public string HostText => _host is null ? "*" : (_subdomains ? "*." : string.Empty) + _host;

    public static bool TryParse(string? text, out MatchPattern? pattern)
    {
        pattern = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim();
        if (text == AllUrls)
        {
            pattern = new MatchPattern(text, null, false, "/*");
            return true;
        }

        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0 || text[..schemeEnd] is not ("https" or "http" or "*"))
        {
            return false;
        }

        var rest = text[(schemeEnd + 3)..];
        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0)
        {
            return false; // A path is required ("/*" at least).
        }

        var host = rest[..slash].ToLowerInvariant();
        var path = rest[slash..];
        if (host == "*")
        {
            pattern = new MatchPattern(text, null, false, path);
            return true;
        }

        var subdomains = host.StartsWith("*.", StringComparison.Ordinal);
        if (subdomains)
        {
            host = host[2..];
        }

        if (host.Length == 0 || host.Contains('*', StringComparison.Ordinal) || host.Contains(':', StringComparison.Ordinal)
            || host.Contains('@', StringComparison.Ordinal) || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            return false;
        }

        pattern = new MatchPattern(text, host, subdomains, path);
        return true;
    }

    public bool IsMatch(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        return MatchesHost(uri.IdnHost) && Glob(_path, uri.PathAndQuery);
    }

    public bool MatchesHost(string host)
    {
        if (_host is null)
        {
            return true;
        }

        host = host.ToLowerInvariant();
        return host == _host || (_subdomains && host.EndsWith("." + _host, StringComparison.Ordinal));
    }

    /// <summary>True when every page this pattern matches is also matched by <paramref name="other"/> (hosts only).</summary>
    public bool IsCoveredBy(MatchPattern other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other._host is null)
        {
            return true;
        }

        if (_host is null)
        {
            return false;
        }

        return _host == other._host
            ? !_subdomains || other._subdomains
            : other._subdomains && _host.EndsWith("." + other._host, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same pattern as a regular expression source over a full address (for the page side,
    /// where content scripts decide whether to run). Only literals, one kind of wildcard and anchors.
    /// </summary>
    public string ToRegexSource()
    {
        var host = _host is null
            ? "[^/?#]+"
            : (_subdomains ? "(?:[^/?#@:]+\\.)?" : string.Empty) + System.Text.RegularExpressions.Regex.Escape(_host);
        var path = string.Join(".*", _path.Split('*').Select(System.Text.RegularExpressions.Regex.Escape));
        return "^https://" + host + "(?::\\d+)?" + path + "(?:#.*)?$";
    }

    public override string ToString() => Text;

    private static bool Glob(string pattern, string text)
    {
        // Iterative '*' matching; no regular expressions, so no pathological patterns.
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (p < pattern.Length && pattern[p] == text[t])
            {
                p++;
                t++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
