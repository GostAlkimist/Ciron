using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Ciron.Personalization;

namespace Ciron.UI.Appearance;

/// <summary>
/// Applies the look of Ciron's own interface: theme, accent and language (RF-PER-01, RF-PER-07).
/// It only touches Avalonia and .NET culture. The engine, the uniform profile and the language
/// announced to sites are out of its reach (CLAUDE.md rule 9).
/// </summary>
public static class PreferencesApplier
{
    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentUICulture;

    /// <summary>Accent colours with at least 4.5:1 contrast against white text (RNF-USA-03).</summary>
    public static Color AccentColor(AccentChoice accent) => accent switch
    {
        AccentChoice.Blue => Color.FromRgb(0x0B, 0x5C, 0xAD),
        AccentChoice.Green => Color.FromRgb(0x0E, 0x7A, 0x3B),
        AccentChoice.Violet => Color.FromRgb(0x6B, 0x3F, 0xA0),
        AccentChoice.Amber => Color.FromRgb(0x8A, 0x5A, 0x00),
        _ => Color.FromRgb(0xC8, 0x10, 0x2E),
    };

    public static CultureInfo CultureFor(UiLanguage language) => language switch
    {
        UiLanguage.Spanish => CultureInfo.GetCultureInfo("es"),
        UiLanguage.English => CultureInfo.GetCultureInfo("en"),
        _ => SystemCulture,
    };

    /// <summary>Sets the interface language; returns true when it changed.</summary>
    public static bool ApplyLanguage(UiLanguage language)
    {
        var culture = CultureFor(language);
        if (Equals(CultureInfo.CurrentUICulture, culture) && Equals(CultureInfo.DefaultThreadCurrentUICulture ?? culture, culture))
        {
            return false;
        }

        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        return true;
    }

    public static void ApplyLook(Application? application, UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (application is null)
        {
            return;
        }

        application.RequestedThemeVariant = preferences.Theme switch
        {
            ThemeChoice.Light => ThemeVariant.Light,
            ThemeChoice.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };

        var accent = AccentColor(preferences.Accent);
        application.Resources["SystemAccentColor"] = accent;
        application.Resources["SystemAccentColorDark1"] = Mix(accent, Colors.Black, 0.15);
        application.Resources["SystemAccentColorDark2"] = Mix(accent, Colors.Black, 0.30);
        application.Resources["SystemAccentColorDark3"] = Mix(accent, Colors.Black, 0.45);
        application.Resources["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.20);
        application.Resources["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.40);
        application.Resources["SystemAccentColorLight3"] = Mix(accent, Colors.White, 0.60);
    }

    private static Color Mix(Color a, Color b, double amount)
        => Color.FromRgb(
            (byte)(a.R + ((b.R - a.R) * amount)),
            (byte)(a.G + ((b.G - a.G) * amount)),
            (byte)(a.B + ((b.B - a.B) * amount)));
}
