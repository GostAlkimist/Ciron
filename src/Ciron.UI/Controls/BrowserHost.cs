using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Ciron.UI.Platform;

namespace Ciron.UI.Controls;

/// <summary>Hosts the engine's native surface inside the Avalonia visual tree. Purely visual.</summary>
public sealed class BrowserHost : NativeControlHost
{
    public static readonly StyledProperty<IBrowserSurface?> SurfaceProperty =
        AvaloniaProperty.Register<BrowserHost, IBrowserSurface?>(nameof(Surface));

    public IBrowserSurface? Surface
    {
        get => GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        => Surface?.Attach(parent) ?? base.CreateNativeControlCore(parent);

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Surface?.Detach(control);
        base.DestroyNativeControlCore(control);
    }
}
