using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Ciron.Shield.Resources;
using Ciron.Shield.Trackers;

namespace Ciron.Shield.Qr;

public enum LinkVerdictLevel
{
    Safe,
    Suspicious,
    Dangerous,
}

/// <summary>Why a link got its verdict. Stable codes for tests; the text is for the user.</summary>
public enum LinkFinding
{
    NotALink,
    TooLong,
    DangerousScheme,
    MaliciousDomain,
    UserInfo,
    Lookalike,
    Punycode,
    MixedScript,
    Shortener,
    IpAddress,
    Http,
    UnusualPort,
    TrackingRemoved,

    /// <summary>The link detector is turned off: nothing was checked.</summary>
    NotAnalyzed,
}

public sealed record LinkReason(LinkFinding Finding, LinkVerdictLevel Level, string Message);

/// <summary>
/// Verdict for a link or QR content (RF-QR-03): level, the address without tracking parameters
/// and the reasons in plain language. <see cref="CleanUri"/> is null when Ciron must not open it.
/// </summary>
public sealed record LinkVerdict(LinkVerdictLevel Level, Uri? CleanUri, IReadOnlyList<LinkReason> Reasons, string Original)
{
    public bool CanOpen => CleanUri is not null && Level != LinkVerdictLevel.Dangerous;
}

/// <summary>
/// Local analysis of links and QR codes before anything is requested (RF-QR-02, RF-QR-04):
/// dangerous schemes, known dangerous domains (signed list), shorteners, tracking parameters and
/// deceptive names (punycode, mixed alphabets, look-alikes of well-known sites). Pure computation:
/// it has no network access and sends the address nowhere.
/// </summary>
/// <summary>What <see cref="LinkAnalyzer.Inspect"/> found. Each finding carries the level the built-in rules give it.</summary>
public sealed record LinkInspection(string Original, Uri? CleanUri, IReadOnlyList<LinkReason> Findings);

public sealed class LinkAnalyzer
{
    private const int MaxLength = 2048;

    private static readonly string[] DangerousSchemes =
    [
        "javascript", "intent", "data", "file", "content", "vbscript", "blob", "about", "view-source",
        "android-app", "market", "sms", "smsto", "tel", "mailto", "wifi", "geo", "ftp",
    ];

    private static readonly HashSet<string> Shorteners = new(StringComparer.Ordinal)
    {
        "bit.ly", "t.co", "tinyurl.com", "goo.gl", "ow.ly", "is.gd", "buff.ly", "cutt.ly", "rebrand.ly",
        "t.ly", "shorturl.at", "rb.gy", "tiny.cc", "lnkd.in", "s.id", "v.gd", "x.co", "bl.ink", "short.io",
        "qrco.de", "qr.link", "me-qr.com", "l.ead.me", "qrfy.com", "scnv.io", "adf.ly", "bc.vc", "soo.gd",
        "trib.al", "dlvr.it", "fb.me", "amzn.to", "youtu.be", "wa.me", "g.co", "aka.ms", "apple.co",
    };

    // Shorteners that only ever point to their own, well-known service are not hidden destinations.
    private static readonly HashSet<string> OwnServiceShorteners = new(StringComparer.Ordinal)
    {
        "youtu.be", "wa.me", "g.co", "aka.ms", "apple.co", "amzn.to", "fb.me",
    };

    /// <summary>Names people are most often tricked with. The registrable label only.</summary>
    private static readonly string[] WellKnownNames =
    [
        "google", "gmail", "youtube", "facebook", "instagram", "whatsapp", "telegram", "twitter", "tiktok",
        "microsoft", "outlook", "office", "apple", "icloud", "amazon", "netflix", "paypal", "mercadolibre",
        "mercadopago", "bancolombia", "davivienda", "nequi", "daviplata", "bbva", "santander", "binance",
        "coinbase", "wikipedia", "linkedin", "dropbox", "github", "spotify", "ebay", "yahoo", "univalle",
    ];

    private static readonly IdnMapping Idn = new();

    private readonly TrackerList _malicious;

    public LinkAnalyzer(TrackerList? maliciousDomains = null)
    {
        _malicious = maliciousDomains ?? TrackerList.Empty;
    }

    /// <summary>The list of dangerous domains shipped inside the app.</summary>
    public static TrackerList LoadBuiltInMaliciousList()
    {
        const string name = "Ciron.Shield.Qr.lists.malicious-base.txt";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Embedded resource '{name}' not found.");
        using var reader = new StreamReader(stream);
        return TrackerList.Parse(reader.ReadToEnd());
    }

    public LinkVerdict Analyze(string? content)
    {
        var inspection = Inspect(content);
        var level = inspection.Findings.Count == 0 ? LinkVerdictLevel.Safe : inspection.Findings.Max(r => r.Level);
        return new LinkVerdict(level, level == LinkVerdictLevel.Dangerous ? null : inspection.CleanUri, inspection.Findings, inspection.Original);
    }

    /// <summary>
    /// The facts about a link, without the final verdict: what was found and the address without
    /// tracking parameters (null when it is not a web address at all). Works on the device only.
    /// </summary>
    public LinkInspection Inspect(string? content)
    {
        var original = content?.Trim() ?? string.Empty;
        if (original.Length == 0)
        {
            return Refuse(original, LinkFinding.NotALink, ShieldStrings.Link_NotALink, LinkVerdictLevel.Suspicious);
        }

        if (original.Length > MaxLength)
        {
            return Refuse(original[..MaxLength], LinkFinding.TooLong, ShieldStrings.Link_TooLong, LinkVerdictLevel.Suspicious);
        }

        // Control characters and spaces are never part of a real address.
        if (original.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return Refuse(original, LinkFinding.NotALink, ShieldStrings.Link_NotALink, LinkVerdictLevel.Suspicious);
        }

        var colon = original.IndexOf(':', StringComparison.Ordinal);
        var scheme = colon > 0 ? original[..colon].ToLowerInvariant() : null;
        if (scheme is not null && Array.IndexOf(DangerousSchemes, scheme) >= 0)
        {
            return Refuse(original, LinkFinding.DangerousScheme, ShieldStrings.Link_DangerousScheme, LinkVerdictLevel.Dangerous);
        }

        var hasWebScheme = scheme is "http" or "https" && original.AsSpan(colon).StartsWith("://");
        var candidate = hasWebScheme ? original : "https://" + original;
        if ((scheme is not null && !hasWebScheme && !LooksLikeHostWithPort(original))
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Host.Length == 0
            || (!uri.Host.Contains('.', StringComparison.Ordinal) && !IPAddress.TryParse(uri.Host, out _)))
        {
            return Refuse(original, LinkFinding.NotALink, ShieldStrings.Link_NotALink, LinkVerdictLevel.Suspicious);
        }

        var reasons = new List<LinkReason>();
        var host = uri.IdnHost.ToLowerInvariant();

        if (uri.UserInfo.Length > 0)
        {
            reasons.Add(new LinkReason(LinkFinding.UserInfo, LinkVerdictLevel.Dangerous, ShieldStrings.Link_UserInfo));
        }

        if (_malicious.IsTracker(host))
        {
            reasons.Add(new LinkReason(LinkFinding.MaliciousDomain, LinkVerdictLevel.Dangerous, ShieldStrings.Link_Malicious));
        }

        var isIp = uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6;
        if (isIp)
        {
            reasons.Add(new LinkReason(LinkFinding.IpAddress, LinkVerdictLevel.Suspicious, ShieldStrings.Link_IpAddress));
        }
        else
        {
            AddNameFindings(host, reasons);
        }

        if (Shorteners.Contains(host) && !OwnServiceShorteners.Contains(host))
        {
            reasons.Add(new LinkReason(LinkFinding.Shortener, LinkVerdictLevel.Suspicious, ShieldStrings.Link_Shortener));
        }

        if (!uri.IsDefaultPort && uri.Port is not (443 or 80))
        {
            reasons.Add(new LinkReason(LinkFinding.UnusualPort, LinkVerdictLevel.Suspicious, ShieldStrings.Link_Port));
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            reasons.Add(new LinkReason(LinkFinding.Http, LinkVerdictLevel.Suspicious, ShieldStrings.Link_Http));
            uri = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = uri.IsDefaultPort ? -1 : uri.Port }.Uri;
        }

        var clean = TrackingParameterCleaner.Clean(uri);
        if (!ReferenceEquals(clean, uri))
        {
            reasons.Add(new LinkReason(LinkFinding.TrackingRemoved, LinkVerdictLevel.Safe, ShieldStrings.Link_TrackingRemoved));
        }

        return new LinkInspection(original, clean, reasons);
    }

    /// <summary>Text shown when there is nothing to warn about.</summary>
    public static string NothingFoundMessage => ShieldStrings.Link_Ok;

    private static LinkInspection Refuse(string original, LinkFinding finding, string message, LinkVerdictLevel level)
        => new(original, null, [new LinkReason(finding, level, message)]);

    // "example.org:8443/x": a host with a port, not a scheme.
    private static bool LooksLikeHostWithPort(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var rest = text.AsSpan(colon + 1);
        var end = rest.IndexOfAny('/', '?', '#');
        var port = end < 0 ? rest : rest[..end];
        return text[..colon].Contains('.', StringComparison.Ordinal)
               && port.Length is > 0 and <= 5
               && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static void AddNameFindings(string asciiHost, List<LinkReason> reasons)
    {
        string unicodeHost;
        try
        {
            unicodeHost = Idn.GetUnicode(asciiHost);
        }
        catch (ArgumentException)
        {
            unicodeHost = asciiHost;
        }

        var labels = unicodeHost.Split('.');
        var hasNonAscii = false;
        var mixed = false;
        foreach (var label in labels)
        {
            var scripts = ScriptsOf(label);
            hasNonAscii |= label.Any(c => c > 127);
            mixed |= scripts > 1;
        }

        if (mixed)
        {
            reasons.Add(new LinkReason(LinkFinding.MixedScript, LinkVerdictLevel.Dangerous, ShieldStrings.Link_MixedScript));
        }
        else if (hasNonAscii || asciiHost.Contains("xn--", StringComparison.Ordinal))
        {
            reasons.Add(new LinkReason(LinkFinding.Punycode, LinkVerdictLevel.Suspicious, ShieldStrings.Link_Punycode));
        }

        // Look-alikes: compare every label and the registrable name, after undoing the usual tricks.
        foreach (var label in labels.Take(Math.Max(1, labels.Length - 1)))
        {
            foreach (var part in label.Split('-'))
            {
                var skeleton = Skeleton(part);
                var known = Array.Find(WellKnownNames, name => name == skeleton);
                if (known is not null && part != known)
                {
                    reasons.Add(new LinkReason(
                        LinkFinding.Lookalike,
                        LinkVerdictLevel.Dangerous,
                        string.Format(CultureInfo.CurrentCulture, ShieldStrings.Link_Lookalike, known)));
                    return;
                }
            }
        }
    }

    // Counts the alphabets used by the letters of a label (digits and hyphens belong to none).
    private static int ScriptsOf(string label)
    {
        var latin = false;
        var cyrillic = false;
        var greek = false;
        var other = false;
        foreach (var c in label)
        {
            if (!char.IsLetter(c))
            {
                continue;
            }

            if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= 'À' and <= 'ɏ'))
            {
                latin = true;
            }
            else if (c is >= 'Ѐ' and <= 'ԯ')
            {
                cyrillic = true;
            }
            else if (c is >= 'Ͱ' and <= 'Ͽ')
            {
                greek = true;
            }
            else
            {
                other = true;
            }
        }

        return (latin ? 1 : 0) + (cyrillic ? 1 : 0) + (greek ? 1 : 0) + (other ? 1 : 0);
    }

    // Maps the usual substitutions back to plain Latin letters: digits, Cyrillic/Greek twins, accents.
    private static string Skeleton(string label)
    {
        var builder = new StringBuilder(label.Length);
        foreach (var c in label.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(c switch
            {
                '0' => 'o',
                '1' => 'l',
                '3' => 'e',
                '4' => 'a',
                '5' => 's',
                '7' => 't',
                '8' => 'b',
                'а' => 'a', // Cyrillic
                'е' => 'e',
                'о' => 'o',
                'р' => 'p',
                'с' => 'c',
                'х' => 'x',
                'у' => 'y',
                'і' => 'i',
                'ј' => 'j',
                'ѕ' => 's',
                'һ' => 'h',
                'ԁ' => 'd',
                'ԛ' => 'q',
                'ԝ' => 'w',
                'ο' => 'o', // Greek
                'α' => 'a',
                'ρ' => 'p',
                'ν' => 'v',
                'ι' => 'i',
                'κ' => 'k',
                'ı' => 'i', // dotless i
                _ => char.ToLowerInvariant(c),
            });
        }

        return builder.ToString().Replace("rn", "m", StringComparison.Ordinal).Replace("vv", "w", StringComparison.Ordinal);
    }
}
