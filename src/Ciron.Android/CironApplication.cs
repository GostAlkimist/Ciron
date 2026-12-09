using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.Android.Engine;
using Ciron.Engine;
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
        services.AddSingleton<AndroidWebViewEngine>();
        services.AddSingleton<IBrowserEngine>(sp => sp.GetRequiredService<AndroidWebViewEngine>());
        services.AddSingleton<IBrowserSurface>(sp => sp.GetRequiredService<AndroidWebViewEngine>());
        // The protected network (P0.3) and the session are registered once the Shield can connect.
    }
}
