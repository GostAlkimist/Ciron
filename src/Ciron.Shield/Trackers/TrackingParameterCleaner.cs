namespace Ciron.Shield.Trackers;

/// <summary>
/// Removes tracking parameters from URLs before navigating and before sharing
/// (RF-ESC-16, RF-NAV-06, PV-11). Only the query is touched; every other parameter keeps its
/// position and exact text.
/// </summary>
public static class TrackingParameterCleaner
{
    private static readonly string[] Prefixes = ["utm_", "pk_", "piwik_", "hsa_", "mtm_", "stm_", "vero_", "oly_"];

    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "gad_source", "msclkid", "twclid", "ttclid",
        "li_fat_id", "igshid", "igsh", "yclid", "ysclid", "mc_eid", "mc_cid", "mkt_tok", "_hsenc", "_hsmi",
        "__hssc", "__hstc", "__hsfp", "hsctatracking", "_openstat", "wickedid", "s_cid", "s_kwcid", "ef_id",
        "rb_clickid", "srsltid", "epik", "irclickid", "ncid", "cmpid", "ref_src", "ref_url", "_ga", "_gl",
        "_branch_match_id", "_bta_tid", "_bta_c", "trk_contact", "trk_msg", "trk_module", "trk_sid",
        "oft_id", "oft_k", "oft_lk", "oft_d", "oft_c", "oft_ck", "oft_ids", "oft_sk",
    };

    /// <summary>True for a parameter name that only serves to track the visitor.</summary>
    public static bool IsTrackingParameter(ReadOnlySpan<char> name)
    {
        foreach (var prefix in Prefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return Names.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name);
    }

    /// <summary>True when <see cref="Clean"/> would change the address.</summary>
    public static bool NeedsCleaning(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || uri.Query.Length <= 1)
        {
            return false;
        }

        foreach (var part in uri.Query.AsSpan(1).Split('&'))
        {
            if (IsTrackingParameter(NameOf(uri.Query.AsSpan(1)[part])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The same address without tracking parameters. Returns the same instance when nothing changes.</summary>
    public static Uri Clean(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!NeedsCleaning(uri))
        {
            return uri;
        }

        var kept = new List<string>();
        foreach (var part in uri.Query[1..].Split('&'))
        {
            if (part.Length > 0 && !IsTrackingParameter(NameOf(part)))
            {
                kept.Add(part);
            }
        }

        var absolute = uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.UserInfo | UriComponents.Path, UriFormat.UriEscaped);
        var query = kept.Count == 0 ? string.Empty : "?" + string.Join('&', kept);
        return new Uri(absolute + query + uri.Fragment);
    }

    private static ReadOnlySpan<char> NameOf(ReadOnlySpan<char> part)
    {
        var equals = part.IndexOf('=');
        return equals < 0 ? part : part[..equals];
    }
}
