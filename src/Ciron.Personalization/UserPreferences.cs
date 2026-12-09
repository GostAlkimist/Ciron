using System.Collections.Immutable;

namespace Ciron.Personalization;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>Accent colours of Ciron's own interface. Fixed set, all with AA contrast on both themes.</summary>
public enum AccentChoice
{
    Crimson,
    Blue,
    Green,
    Violet,
    Amber,
}

public enum ToolbarPosition
{
    Bottom,
    Top,
}

public enum HomePageKind
{
    QuickLinks,
    Blank,
    Url,
}

public enum UiLanguage
{
    System,
    Spanish,
    English,
}

/// <summary>A search engine: a name and an https address with "%s" where the query goes (RF-PER-02).</summary>
public sealed record SearchEngineEntry(string Name, string Template);

/// <summary>A quick link of the start page: chosen by the user, never sponsored (RF-PER-03).</summary>
public sealed record QuickLink(string Title, string Address);

/// <summary>
/// Everything the user can personalize (RF-PER-01..07). None of these values is ever shown to
/// sites or changes the uniform profile (CLAUDE.md rule 9, PV-13): they only change Ciron's own
/// interface, where Ciron sends the user, or what Ciron declines to download.
/// </summary>
public sealed record UserPreferences
{
    public const double MinTextScale = 0.85;
    public const double MaxTextScale = 1.6;

    /// <summary>Privacy-respecting engines offered out of the box; the first one is the default (CA-03, provisional).</summary>
    public static ImmutableList<SearchEngineEntry> BuiltInSearchEngines { get; } =
    [
        new("DuckDuckGo", "https://duckduckgo.com/?q=%s"),
        new("Startpage", "https://www.startpage.com/sp/search?query=%s"),
        new("Brave Search", "https://search.brave.com/search?q=%s"),
        new("Mojeek", "https://www.mojeek.com/search?q=%s"),
    ];

    public static UserPreferences Default { get; } = new();

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    public AccentChoice Accent { get; init; } = AccentChoice.Crimson;

    /// <summary>Android default: address bar at the bottom.</summary>
    public ToolbarPosition Toolbar { get; init; } = ToolbarPosition.Bottom;

    public ImmutableList<SearchEngineEntry> SearchEngines { get; init; } = BuiltInSearchEngines;

    /// <summary>Name of the default search engine; always one of <see cref="SearchEngines"/>.</summary>
    public string DefaultSearchEngine { get; init; } = BuiltInSearchEngines[0].Name;

    public HomePageKind HomePage { get; init; } = HomePageKind.QuickLinks;

    public string HomeUrl { get; init; } = string.Empty;

    public ImmutableList<QuickLink> QuickLinks { get; init; } = [];

    /// <summary>Scale of Ciron's own texts. Pages are not zoomed: sites would be able to measure it.</summary>
    public double TextScale { get; init; } = 1.0;

    public bool HighContrast { get; init; }

    /// <summary>Do not download web fonts, video/audio files or heavy image formats (RF-PER-05).</summary>
    public bool DataSaver { get; init; }

    /// <summary>Darken pages over the picture; the site still reads "light" (RF-PER-06).</summary>
    public bool DarkenPages { get; init; }

    /// <summary>Language of Ciron's interface, independent of the one announced to sites (RF-PER-07).</summary>
    public UiLanguage Language { get; init; } = UiLanguage.System;

    [System.Text.Json.Serialization.JsonIgnore]
    public SearchEngineEntry CurrentSearchEngine
        => SearchEngines.Find(e => e.Name == DefaultSearchEngine) ?? SearchEngines[0];
}
