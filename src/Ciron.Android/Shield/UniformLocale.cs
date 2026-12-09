using Android.OS;
using Java.Util;

namespace Ciron.Android.Shield;

/// <summary>
/// Fixes the Java default locale to the uniform profile's language. Android System WebView builds
/// its Accept-Language header and navigator.languages from this list, and has no other API to set
/// them (RF-ESC-10). It must run before the first WebView is created. The interface language of
/// Ciron is not affected: it follows the .NET culture, read from the system at start-up.
/// </summary>
internal static class UniformLocale
{
    public static void Apply(string languageTag)
    {
        var locale = Locale.ForLanguageTag(languageTag);
        Locale.Default = locale;
        LocaleList.Default = new LocaleList(locale);
    }
}
