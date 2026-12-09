namespace Ciron.Core.Navigation;

/// <summary>
/// Turns what the user typed in the address bar into a web address. Fase 0 version: only http(s)
/// addresses and bare host names; searches arrive with RF-NAV-01 (P1.1). Upgrades to HTTPS (RF-NAV-03).
/// </summary>
public static class AddressInput
{
    public static bool TryParse(string? text, out Uri uri)
    {
        uri = null!;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value) || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var absolute)
                || (absolute.Scheme != Uri.UriSchemeHttps && absolute.Scheme != Uri.UriSchemeHttp)
                || string.IsNullOrEmpty(absolute.Host))
            {
                return false; // javascript:, file:, intent: and friends never come from the bar.
            }

            uri = Upgrade(absolute);
            return true;
        }

        if (!value.Contains('.', StringComparison.Ordinal)
            || !Uri.TryCreate("https://" + value, UriKind.Absolute, out var guessed)
            || string.IsNullOrEmpty(guessed.Host))
        {
            return false;
        }

        uri = guessed;
        return true;
    }

    private static Uri Upgrade(Uri uri)
    {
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
}
