namespace Ciron.UI.Platform;

/// <summary>
/// Opens something outside Ciron: a downloaded file in the app that handles it, or a web address in
/// another app (e.g. the store page to update the WebView, RF-ACT-02). The platform provides it;
/// where there is none, the action simply does nothing.
/// </summary>
public interface IExternalOpener
{
    /// <summary>Opens a downloaded file with the system, after the user confirmed (RF-NAV-08).</summary>
    void OpenDownload(string path, string? mimeType);

    /// <summary>Opens a web address in another app.</summary>
    void OpenExternal(Uri uri);
}
