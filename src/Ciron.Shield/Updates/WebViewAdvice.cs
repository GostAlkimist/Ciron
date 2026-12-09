using Ciron.Shield.Resources;

namespace Ciron.Shield.Updates;

/// <summary>
/// The warning shown when the system WebView is too old or lacks a feature the Shield needs,
/// above all PROXY_OVERRIDE (RF-ACT-02, SUP-03). It carries the reason in the user's language and a
/// link to update the WebView. While this is present the Shield fails closed: Ciron does not
/// navigate (rule 2). The message never leaks that the platform is Android.
/// </summary>
/// <param name="Reason">Why the WebView is not enough, in the user's language.</param>
/// <param name="UpdateUri">Where to update the WebView, or null when there is nowhere to send the user.</param>
public sealed record WebViewAdvice(string Reason, Uri? UpdateUri)
{
    /// <summary>The Google Play page of Android System WebView (https; the app opens market:// when it can).</summary>
    public static Uri PlayStoreWebView { get; } = new("https://play.google.com/store/apps/details?id=com.google.android.webview");

    /// <summary>The system WebView does not support PROXY_OVERRIDE, so traffic cannot be forced through Tor.</summary>
    public static WebViewAdvice ProxyOverrideMissing { get; } = new(ShieldStrings.WebView_NoProxyOverride, PlayStoreWebView);

    /// <summary>The WebView cannot apply the uniform profile at document start.</summary>
    public static WebViewAdvice DocumentStartMissing { get; } = new(ShieldStrings.WebView_NoDocumentStart, PlayStoreWebView);
}
