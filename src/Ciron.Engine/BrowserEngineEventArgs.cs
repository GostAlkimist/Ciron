namespace Ciron.Engine;

/// <summary>A request about to leave the engine. Set <see cref="Block"/> to cancel it.</summary>
public sealed class RequestStartingEventArgs(Uri uri, bool isMainFrame, string method) : EventArgs
{
    public Uri Uri { get; } = uri;

    public bool IsMainFrame { get; } = isMainFrame;

    public string Method { get; } = method;

    /// <summary>When true the engine answers the request locally with an empty "blocked" response.</summary>
    public bool Block { get; set; }
}

/// <summary>Why a main-frame navigation failed.</summary>
public enum NavigationFailure
{
    None,

    /// <summary>Network, DNS, proxy or timeout failure.</summary>
    Network,

    /// <summary>Invalid, expired or untrusted certificate. Never bypassable (RF-NAV-04).</summary>
    Certificate,
}

/// <summary>Result of a main-frame navigation.</summary>
public sealed class NavigationCompletedEventArgs(Uri? uri, bool isSuccess, string? error, NavigationFailure failure = NavigationFailure.None) : EventArgs
{
    public NavigationFailure Failure { get; } = isSuccess ? NavigationFailure.None : failure == NavigationFailure.None ? NavigationFailure.Network : failure;

    public Uri? Uri { get; } = uri;

    public bool IsSuccess { get; } = isSuccess;

    /// <summary>Engine error description, without the URL.</summary>
    public string? Error { get; } = error;
}

/// <summary>A console message written by a page script.</summary>
public sealed class ConsoleMessageEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}

/// <summary>A text message a page sent through the engine's message object.</summary>
/// <param name="Body">The text.</param>
/// <param name="SourceOrigin">Origin of the frame that sent it, as seen by the engine (not by the page).</param>
/// <param name="IsMainFrame">Whether it came from the top frame.</param>
public sealed record WebMessage(string? Body, string? SourceOrigin, bool IsMainFrame);

/// <summary>
/// The engine reports that the page asked to download a file instead of displaying it (RF-NAV-08).
/// Ciron handles the transfer itself (through the Shield's tunnel), so the engine must not download
/// it: a handler sets <see cref="Handled"/> to say Ciron took it.
/// </summary>
public sealed class DownloadRequestedEventArgs(Uri uri, string? suggestedName, string? mimeType, long contentLength) : EventArgs
{
    public Uri Uri { get; } = uri;

    /// <summary>The name the site suggested, if any; never trusted as a path.</summary>
    public string? SuggestedName { get; } = suggestedName;

    public string? MimeType { get; } = mimeType;

    /// <summary>Length the site announced, or 0 when unknown.</summary>
    public long ContentLength { get; } = contentLength;

    /// <summary>Set by the host once it has taken the download, so the engine does nothing.</summary>
    public bool Handled { get; set; }
}
