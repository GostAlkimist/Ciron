using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.Android.Engine;
using Ciron.Android.Shield;
using Ciron.Core;
using Ciron.Core.Navigation;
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

        // Without these WebView features the Shield can never be Active (RNF-FIA-03, RF-ACT-02).
        var platformFactory = new AndroidEngineFactory();
        var unsupported = !WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript)
            ? "Actualiza Android System WebView desde Google Play: esta versión no permite aplicar el perfil uniforme."
            : platformFactory.IsolationUnavailableReason;

        services.AddSingleton<IShieldNetwork>(_ => unsupported is null
            ? new ArtiNetwork(nativeLibraryDir, artiDir)
            : new BlockedNetwork(unsupported));
        services.AddSingleton(sp => new ShieldController(sp.GetRequiredService<IShieldNetwork>()));

        // Every tab's engine is born behind the Shield with the uniform profile as its first
        // document-start script (CLAUDE.md rule 5). One noise seed per app session (RF-ESC-09).
        services.AddSingleton<IBrowserEngineFactory>(sp => new ShieldedEngineFactory(
            platformFactory,
            sp.GetRequiredService<ShieldController>(),
            UniformProfile.Load("android-v1", WebViewChromeMajor()),
            UniformProfile.NewSessionSeed()));
        services.AddSingleton(_ => new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
        services.AddSingleton<BrowserSession>();
        services.AddSingleton<IBrowserSurface>(sp => new AndroidBrowserSurface(sp.GetRequiredService<BrowserSession>().Tabs));
    }

    // Only the major version of the installed WebView fills the uniform User-Agent, so the UA stays
    // coherent with the engine's real features. The fallback is a recent stable major.
    private int WebViewChromeMajor()
        => UniformProfile.ParseChromeMajor(WebViewCompat.GetCurrentWebViewPackage(this)?.VersionName, fallback: 140);
}
