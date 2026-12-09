namespace Ciron.Core.Navigation;

/// <summary>
/// A search engine as a URL template with "%s" for the query (RF-PER-02).
/// </summary>
public sealed record SearchEngine(string Name, string UrlTemplate)
{
    /// <summary>
    /// Provisional default until CA-03 is decided: privacy-respecting and needs no agreement
    /// to be linked. The user-editable list arrives with RF-PER-02 (P1.7).
    /// </summary>
    public static SearchEngine ProvisionalDefault { get; } = new("DuckDuckGo", "https://duckduckgo.com/?q=%s");

    /// <summary>Host of the engine; also the site a proxy test connects to (CU-07).</summary>
    public string Host => new Uri(UrlTemplate.Replace("%s", "x", StringComparison.Ordinal)).IdnHost;

    public Uri BuildSearchUri(string query)
        => new(UrlTemplate.Replace("%s", Uri.EscapeDataString(query.Trim()), StringComparison.Ordinal));

    /// <summary>A template is valid when it is an https URL that contains "%s".</summary>
    public static bool IsValidTemplate(string? template)
        => template is not null
            && template.Contains("%s", StringComparison.Ordinal)
            && Uri.TryCreate(template.Replace("%s", "x", StringComparison.Ordinal), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;
}
