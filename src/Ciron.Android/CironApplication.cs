using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.Android.Engine;
using Ciron.Android.Shield;
using Ciron.Core;
using Ciron.Engine;
using Ciron.Shield;
using Ciron.Shield.Network;
using Ciron.UI;
using Ciron.UI.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Ciron.Android;

[Application]
public class CironApplication : AvaloniaAndroidApplication<App>
{
    protected CironApplication(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        App.RegisterPlatformServices = RegisterServices;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    private void RegisterServices(IServiceCollection services)
    {
        var nativeLibraryDir = ApplicationInfo?.NativeLibraryDir ?? string.Empty;
        var artiDir = Path.Combine(FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "arti");
        Directory.CreateDirectory(artiDir);

        services.AddSingleton<AndroidWebViewEngine>();
        services.AddSingleton<IBrowserEngine>(sp => sp.GetRequiredService<AndroidWebViewEngine>());
        services.AddSingleton<IBrowserSurface>(sp => sp.GetRequiredService<AndroidWebViewEngine>());
        services.AddSingleton<IShieldNetwork>(_ => new ArtiNetwork(nativeLibraryDir, artiDir));
        services.AddSingleton<ShieldController>();
        services.AddSingleton<BrowserSession>();
    }
}
