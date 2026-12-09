using Avalonia.Platform;

namespace Ciron.UI.Platform;

/// <summary>
/// Opaque native surface of the browser engine, provided by the platform project (Ciron.Android).
/// The UI only hosts the handle; it never sees or drives the web control (RES-02): navigation and
/// everything else goes through IBrowserEngine (through Ciron.Core).
/// </summary>
public interface IBrowserSurface
{
    /// <summary>Attaches the engine's native view under <paramref name="parent"/> and returns its handle.</summary>
    IPlatformHandle Attach(IPlatformHandle parent);

    /// <summary>Detaches the native view from the handle returned by <see cref="Attach"/>.</summary>
    void Detach(IPlatformHandle handle);
}
