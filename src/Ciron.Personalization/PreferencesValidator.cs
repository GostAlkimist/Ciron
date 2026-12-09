using System.Collections.Immutable;

namespace Ciron.Personalization;

/// <summary>Why a value typed by the user was not accepted. The UI turns it into a message.</summary>
public enum PreferenceError
{
    None,
    NameRequired,
    NameTaken,
    TemplateNeedsPlaceholder,
    AddressMustBeHttps,
    LastSearchEngine,
}

/// <summary>
/// Rules for values the user types. Addresses must be https (RI-COM-02) and a search template
/// needs "%s". <see cref="Normalize"/> repairs whatever a stored or imported file may bring.
/// </summary>
public static class PreferencesValidator
{
    public const int MaxNameLength = 40;
    public const int MaxAddressLength = 2048;
    public const int MaxSearchEngines = 20;
    public const int MaxQuickLinks = 24;

    public static PreferenceError CheckSearchEngine(string? name, string? template)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            return PreferenceError.NameRequired;
        }

        if (template is null || !template.Contains("%s", StringComparison.Ordinal))
        {
            return PreferenceError.TemplateNeedsPlaceholder;
        }

        return IsHttpsAddress(template.Replace("%s", "x", StringComparison.Ordinal))
            ? PreferenceError.None
            : PreferenceError.AddressMustBeHttps;
    }

    public static PreferenceError CheckAddress(string? address)
        => IsHttpsAddress(address) ? PreferenceError.None : PreferenceError.AddressMustBeHttps;

    public static bool IsHttpsAddress(string? address)
        => address is { Length: > 0 and <= MaxAddressLength }
           && Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && uri.Host.Contains('.', StringComparison.Ordinal)
           && uri.UserInfo.Length == 0;

    /// <summary>Returns valid preferences: out-of-range or malformed values go back to their default.</summary>
    public static UserPreferences Normalize(UserPreferences? value)
    {
        var p = value ?? UserPreferences.Default;
        var d = UserPreferences.Default;

        var engines = (p.SearchEngines ?? [])
            .Where(e => e is not null && CheckSearchEngine(e.Name, e.Template) == PreferenceError.None)
            .Select(e => new SearchEngineEntry(e.Name.Trim(), e.Template.Trim()))
            .DistinctBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSearchEngines)
            .ToImmutableList();
        if (engines.IsEmpty)
        {
            engines = d.SearchEngines;
        }

        var links = (p.QuickLinks ?? [])
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Title) && IsHttpsAddress(l.Address))
            .Select(l => new QuickLink(l.Title.Trim()[..Math.Min(l.Title.Trim().Length, MaxNameLength)], l.Address.Trim()))
            .Take(MaxQuickLinks)
            .ToImmutableList();

        var homeUrl = IsHttpsAddress(p.HomeUrl) ? p.HomeUrl.Trim() : string.Empty;
        var home = Enum.IsDefined(p.HomePage) ? p.HomePage : d.HomePage;
        if (home == HomePageKind.Url && homeUrl.Length == 0)
        {
            home = d.HomePage;
        }

        return p with
        {
            Theme = Enum.IsDefined(p.Theme) ? p.Theme : d.Theme,
            Accent = Enum.IsDefined(p.Accent) ? p.Accent : d.Accent,
            Toolbar = Enum.IsDefined(p.Toolbar) ? p.Toolbar : d.Toolbar,
            Language = Enum.IsDefined(p.Language) ? p.Language : d.Language,
            SearchEngines = engines,
            DefaultSearchEngine = engines.Find(e => e.Name == p.DefaultSearchEngine)?.Name ?? engines[0].Name,
            HomePage = home,
            HomeUrl = homeUrl,
            QuickLinks = links,
            TextScale = double.IsFinite(p.TextScale)
                ? Math.Clamp(p.TextScale, UserPreferences.MinTextScale, UserPreferences.MaxTextScale)
                : d.TextScale,
        };
    }
}
