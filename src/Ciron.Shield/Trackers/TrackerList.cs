using System.Collections.Frozen;

namespace Ciron.Shield.Trackers;

/// <summary>
/// A set of tracker domains with constant-time lookups by domain (RF-ESC-15, RNF-REN-04).
/// A host matches when it, or any parent domain, is in the set. Immutable: an update builds a
/// new list and swaps it.
/// </summary>
public sealed class TrackerList
{
    private readonly FrozenSet<string> _domains;
    private readonly FrozenSet<string> _exceptions;

    private TrackerList(IEnumerable<string> domains, IEnumerable<string> exceptions, string? version)
    {
        _domains = domains.ToFrozenSet(StringComparer.Ordinal);
        _exceptions = exceptions.ToFrozenSet(StringComparer.Ordinal);
        Version = version;
    }

    public static TrackerList Empty { get; } = new([], [], null);

    public int Count => _domains.Count;

    /// <summary>Value of the "! Version:" header, if the list has one.</summary>
    public string? Version { get; }

    /// <summary>
    /// Parses a list. Accepted lines: a bare domain, a hosts line ("0.0.0.0 domain"), an Adblock
    /// domain rule ("||domain^") and its exception ("@@||domain^"). Comments (#, !) and any rule
    /// that is not a plain domain are ignored, never guessed.
    /// </summary>
    public static TrackerList Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var domains = new HashSet<string>(StringComparer.Ordinal);
        var exceptions = new HashSet<string>(StringComparer.Ordinal);
        string? version = null;

        foreach (var rawLine in text.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (line[0] is '!' or '#')
            {
                var comment = line[1..].Trim();
                if (version is null && comment.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
                {
                    version = comment["Version:".Length..].Trim().ToString();
                }

                continue;
            }

            var target = domains;
            if (line.StartsWith("@@"))
            {
                target = exceptions;
                line = line[2..];
            }

            if (line.StartsWith("||"))
            {
                line = line[2..];
                var end = line.IndexOf('^');
                if (end < 0 || end != line.Length - 1)
                {
                    continue; // Has options or a path: not a plain domain rule.
                }

                line = line[..end];
            }
            else
            {
                var space = line.IndexOfAny(' ', '\t');
                if (space >= 0)
                {
                    var first = line[..space];
                    if (!(first.SequenceEqual("0.0.0.0") || first.SequenceEqual("127.0.0.1") || first.SequenceEqual("::")))
                    {
                        continue;
                    }

                    line = line[(space + 1)..].Trim();
                    var comment = line.IndexOf('#');
                    if (comment >= 0)
                    {
                        line = line[..comment].Trim();
                    }
                }
            }

            if (Normalize(line) is { } domain)
            {
                target.Add(domain);
            }
        }

        return new TrackerList(domains, exceptions, version);
    }

    /// <summary>Both lists together; the version is the other list's (the updated one) when it has one.</summary>
    public TrackerList Union(TrackerList other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new TrackerList(_domains.Concat(other._domains), _exceptions.Concat(other._exceptions), other.Version ?? Version);
    }

    /// <summary>
    /// The listed domain that covers this host (the host itself or a parent), or null.
    /// Exceptions win over blocks at the same or a more specific level.
    /// </summary>
    public string? Match(string? host)
    {
        if (string.IsNullOrEmpty(host) || _domains.Count == 0)
        {
            return null;
        }

        var candidate = host.Length > 0 && host[^1] == '.' ? host[..^1] : host;
        candidate = candidate.ToLowerInvariant();
        while (true)
        {
            if (_exceptions.Contains(candidate))
            {
                return null;
            }

            if (_domains.Contains(candidate))
            {
                return candidate;
            }

            var dot = candidate.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0 || dot == candidate.Length - 1)
            {
                return null;
            }

            candidate = candidate[(dot + 1)..];
        }
    }

    public bool IsTracker(string? host) => Match(host) is not null;

    private static string? Normalize(ReadOnlySpan<char> text)
    {
        if (text.Length is < 4 or > 253 || text.IndexOf('.') <= 0 || text[^1] == '.')
        {
            return null;
        }

        foreach (var c in text)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            {
                return null;
            }
        }

        var domain = text.ToString().ToLowerInvariant();
        return domain is "localhost.localdomain" or "0.0.0.0" ? null : domain;
    }
}
