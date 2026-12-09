using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.Android.Engine;
using Ciron.Android.Shield;
using Ciron.Core;
using Ciron.Engine;
using Ciron.Shield;
using Ciron.Shield.Fingerprint;
using Ciron.Shield.Network;
using Ciron.UI;
using Ciron.UI.Platform;
using AndroidX.WebKit;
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
        services.AddSingleton(sp =>
        {
            // The uniform profile is the first document-start script, before the probe and any
            // extension (CLAUDE.md rule 5). One noise seed per app session (P0.4, RF-ESC-09).
            var engine = sp.GetRequiredService<IBrowserEngine>();
            try
            {
                UniformProfile.Load("android-v1", WebViewChromeMajor()).ApplyTo(engine, UniformProfile.NewSessionSeed());
            }
            catch (NotSupportedException)
            {
                // Without the uniform profile the Shield never becomes Active (RNF-FIA-03).
                return new ShieldController(new BlockedNetwork("Actualiza Android System WebView desde Google Play: esta versión no permite aplicar el perfil uniforme."), engine);
            }

            return new ShieldController(sp.GetRequiredService<IShieldNetwork>(), engine);
        });
        services.AddSingleton<BrowserSession>();
    }

    // Only the major version of the installed WebView fills the uniform User-Agent, so the UA stays
    // coherent with the engine's real features. The fallback is a recent stable major.
    private int WebViewChromeMajor()
        => UniformProfile.ParseChromeMajor(WebViewCompat.GetCurrentWebViewPackage(this)?.VersionName, fallback: 140);
}
