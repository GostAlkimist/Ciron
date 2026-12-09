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

/// <summary>Result of a main-frame navigation.</summary>
public sealed class NavigationCompletedEventArgs(Uri? uri, bool isSuccess, string? error) : EventArgs
{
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
