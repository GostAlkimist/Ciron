using System.Globalization;
using System.Net;
using Ciron.Core.Resources;
using Ciron.Engine;

namespace Ciron.Core.Navigation;

/// <summary>
/// Ciron's own error pages for network and certificate failures (RF-NAV-04). They carry no
/// script, load nothing from the network and show only the host, never the full address.
/// A certificate error page never offers a way to continue.
/// </summary>
public static class ErrorPage
{
    public static string Build(NavigationFailure failure, Uri? failedUri)
    {
        var certificate = failure == NavigationFailure.Certificate;
        return Render(
            certificate ? CoreStrings.Error_Certificate_Title : CoreStrings.Error_Network_Title,
            certificate ? CoreStrings.Error_Certificate_Body : CoreStrings.Error_Network_Body,
            certificate ? "&#9888;" : "&#9675;",
            failedUri is null ? null : string.Format(CultureInfo.CurrentCulture, CoreStrings.Error_Site, failedUri.IdnHost),
            certificate ? null : CoreStrings.Error_Retry_Hint);
    }

    /// <summary>
    /// The "Escudo reconectando" page shown in every tab when the Shield blocks (RF-ESC-03),
    /// with the reason in plain language.
    /// </summary>
    public static string BuildShieldBlocked(string? reason)
        => Render(
            CoreStrings.Shield_Page_Title,
            CoreStrings.Shield_Page_Body,
            "&#9675;",
            string.IsNullOrWhiteSpace(reason) ? null : string.Format(CultureInfo.CurrentCulture, CoreStrings.Shield_Page_Reason, reason),
            CoreStrings.Shield_Page_Hint);

    private static string Render(string title, string body, string mark, string? detail, string? hint)
    {
        var detailHtml = detail is null ? string.Empty : $"<p class=\"site\">{Encode(detail)}</p>";
        var hintHtml = hint is null ? string.Empty : $"<p>{Encode(hint)}</p>";
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

        return $$"""
            <!DOCTYPE html>
            <html lang="{{Encode(language)}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>{{Encode(title)}}</title>
            <style>
              body { font-family: sans-serif; margin: 0; padding: 32px 24px; background: #0E0A10; color: #f2f2f2; line-height: 1.5; }
              h1 { font-size: 1.4rem; }
              .mark { font-size: 2.5rem; color: #FF1E50; }
              .site { color: #c9c9c9; word-break: break-all; }
            </style>
            </head>
            <body>
            <div class="mark" aria-hidden="true">{{mark}}</div>
            <h1>{{Encode(title)}}</h1>
            <p>{{Encode(body)}}</p>
            {{detailHtml}}
            {{hintHtml}}
            </body>
            </html>
            """;
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
