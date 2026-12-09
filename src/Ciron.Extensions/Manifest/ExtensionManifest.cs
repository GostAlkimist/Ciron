namespace Ciron.Extensions.Manifest;

public enum RunAt
{
    DocumentStart,
    DocumentEnd,
    DocumentIdle,
}

public sealed record ContentScript(IReadOnlyList<MatchPattern> Matches, IReadOnlyList<string> Js, IReadOnlyList<string> Css, RunAt RunAt);

public sealed record RuleResource(string Id, string Path, bool Enabled);

/// <summary>
/// A validated manifest: subset of WebExtensions Manifest V3 plus the "ciron" block
/// (skill ciron-extensiones). Only what API level 1 implements can appear here.
/// </summary>
public sealed record ExtensionManifest
{
    public required string Name { get; init; }

    public required Version Version { get; init; }

    public string Description { get; init; } = string.Empty;

    public required Version MinCironVersion { get; init; }

    /// <summary>API permissions, e.g. "storage". Always a subset of <see cref="ManifestParser.Level1Permissions"/>.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    public IReadOnlyList<MatchPattern> HostPermissions { get; init; } = [];

    /// <summary>Reason given for "&lt;all_urls&gt;", shown to the user before installing.</summary>
    public string? AllUrlsReason { get; init; }

    public IReadOnlyList<ContentScript> ContentScripts { get; init; } = [];

    public string? BackgroundScript { get; init; }

    public string? PopupPage { get; init; }

    public string? ActionTitle { get; init; }

    public IReadOnlyList<RuleResource> RuleResources { get; init; } = [];

    public bool Has(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);

    public bool RequestsEveryHost => HostPermissions.Any(p => p.MatchesEveryHost);

    /// <summary>Every file of the package the manifest refers to.</summary>
    public IEnumerable<string> ReferencedFiles()
    {
        foreach (var script in ContentScripts)
        {
            foreach (var file in script.Js.Concat(script.Css))
            {
                yield return file;
            }
        }

        if (BackgroundScript is not null)
        {
            yield return BackgroundScript;
        }

        if (PopupPage is not null)
        {
            yield return PopupPage;
        }

        foreach (var rules in RuleResources)
        {
            yield return rules.Path;
        }
    }
}
