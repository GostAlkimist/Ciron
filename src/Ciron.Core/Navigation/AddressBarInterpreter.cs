using System.Net;

namespace Ciron.Core.Navigation;

/// <summary>What the address bar text means.</summary>
public enum AddressKind
{
    /// <summary>Nothing usable (empty text or a refused scheme).</summary>
    Invalid,
    Url,
    Search,
}

public readonly record struct AddressResult(AddressKind Kind, Uri? Uri);

/// <summary>
/// Decides whether the address bar text is a web address or a search (RF-NAV-01) and upgrades
/// addresses to HTTPS (RF-NAV-03). Only http(s) addresses are ever produced: javascript:, file:,
/// intent: and other schemes typed or pasted in the bar are refused.
/// </summary>
public sealed class AddressBarInterpreter(SearchEngine searchEngine)
{
    private static readonly string[] RefusedSchemes =
        ["javascript:", "data:", "file:", "intent:", "content:", "blob:", "about:", "view-source:", "vbscript:"];

    public SearchEngine SearchEngine { get; set; } = searchEngine;

    public AddressResult Interpret(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return new AddressResult(AddressKind.Invalid, null);
        }

        if (RefusedSchemes.Any(s => value.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            return new AddressResult(AddressKind.Invalid, null);
        }

        if (TryParseUrl(value, out var uri))
        {
            return new AddressResult(AddressKind.Url, uri);
        }

        return new AddressResult(AddressKind.Search, SearchEngine.BuildSearchUri(value));
    }

    /// <summary>Upgrades an http address to https, keeping host, path and query (RF-NAV-03).</summary>
    public static Uri UpgradeToHttps(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Scheme != Uri.UriSchemeHttp)
        {
            return uri;
        }

        var builder = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps };
        if (uri.IsDefaultPort)
        {
            builder.Port = -1;
        }

        return builder.Uri;
    }

    private static bool TryParseUrl(string value, out Uri uri)
    {
        uri = null!;
        if (value.Any(char.IsWhiteSpace))
        {
            return false; // "clima cali" is a search.
        }

        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var absolute)
                || (absolute.Scheme != Uri.UriSchemeHttps && absolute.Scheme != Uri.UriSchemeHttp)
                || string.IsNullOrEmpty(absolute.Host))
            {
                return false;
            }

            uri = UpgradeToHttps(absolute);
            return true;
        }

        // Bare host: needs a dot ("univalle.edu.co"), or be an IP address or "localhost[:port]".
        var hostPart = value.Split('/', '?', '#')[0];
        var host = hostPart.Contains('@', StringComparison.Ordinal) ? string.Empty : hostPart.Split(':')[0];
        var looksLikeHost = host.Length > 0
            && (IsDottedIPv4(host)
                || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || (host.Contains('.', StringComparison.Ordinal)
                    && !host.StartsWith('.')
                    && !host.EndsWith('.')
                    && Uri.CheckHostName(host) == UriHostNameType.Dns
                    && !char.IsDigit(host[(host.LastIndexOf('.') + 1)..][0])));
        if (!looksLikeHost || !Uri.TryCreate("https://" + value, UriKind.Absolute, out var guessed))
        {
            return false;
        }

        uri = guessed;
        return true;
    }

    // IPAddress.TryParse also accepts short legacy forms such as "3.14", which people type as a search.
    private static bool IsDottedIPv4(string host)
        => host.Split('.').Length == 4 && IPAddress.TryParse(host, out _);
}
