using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.Android.Engine;
using Ciron.Android.Shield;
using Ciron.Core;
using Ciron.Android.Storage;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Engine;
using Ciron.Shield;
using Ciron.Shield.Fingerprint;
using Ciron.Shield.Identity;
using Ciron.Shield.Network;
using Ciron.Shield.Signing;
using Ciron.Shield.Trackers;
using Ciron.Shield.Updates;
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
        // RF-ACT-02 / SUP-03: name what is missing in the user's language, with a link to update the
        // WebView. Without PROXY_OVERRIDE or document-start scripts the Shield can never be Active.
        WebViewAdvice? advice = !WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript)
            ? WebViewAdvice.DocumentStartMissing
            : !WebViewFeature.IsFeatureSupported(WebViewFeature.ProxyOverride) || platformFactory.IsolationUnavailableReason is not null
                ? WebViewAdvice.ProxyOverrideMissing
                : null;
        if (advice is not null)
        {
            services.AddSingleton(advice);
        }

        // Network layer with its three levels; Máximo (Tor) is the default (RF-ESC-02, RF-ESC-04).
        if (advice is null)
        {
            var engineProxy = new WebViewEngineProxy();
            var network = new LeveledShieldNetwork(new ArtiNetwork(nativeLibraryDir, artiDir, engineProxy), engineProxy);
            services.AddSingleton<IShieldNetwork>(network);
            services.AddSingleton<IShieldNetworkConfigurator>(network);
            services.AddSingleton<ITunnelConnectorProvider>(network);
        }
        else
        {
            services.AddSingleton<IShieldNetwork>(new BlockedNetwork(advice.Reason));
        }

        services.AddSingleton(sp => new ShieldController(sp.GetRequiredService<IShieldNetwork>()));

        // The WebView takes Accept-Language from the app locale: fix it to the profile's before any
        // WebView exists (RF-ESC-10). Ciron's own texts keep the user's language (.NET culture).
        var fingerprint = new FingerprintShield(UniformProfile.Load("android-v1", WebViewChromeMajor()), UniformProfile.NewSessionSeed());
        UniformLocale.Apply(fingerprint.Profile.PrimaryLanguage);

        // Every tab's engine is born behind the Shield with the uniform profile as its first
        // document-start script (CLAUDE.md rule 5). One noise seed per app session (RF-ESC-09).
        services.AddSingleton<IBrowserEngineFactory>(sp => new ShieldedEngineFactory(
            platformFactory,
            sp.GetRequiredService<ShieldController>(),
            fingerprint,
            sp.GetRequiredService<TrackerShield>()));
        // Layer 5: tracker blocking with the built-in list, plus signed weekly updates through the
        // tunnel once the project publishes an address and its Ed25519 key (RF-ESC-15, RF-ESC-17).
        var builtInList = TrackerShield.LoadBuiltInList();
        services.AddSingleton(_ => new TrackerShield(builtInList));
        services.AddSingleton(sp =>
        {
            var updater = new TrackerListUpdater(
                sp.GetRequiredService<TrackerShield>(),
                builtInList,
                CironTrust.IsConfigured
                    ? new ListUpdateOptions(CironTrust.TrackerListUri, CironTrust.ProjectPublicKey)
                    : ListUpdateOptions.NotConfigured,
                Path.Combine(FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "lists"),
                () => sp.GetService<ITunnelConnectorProvider>() is { } tunnel ? TunnelHttp.Create(tunnel) : null);
            updater.LoadStored();
            var shield = sp.GetRequiredService<ShieldController>();
            shield.StatusChanged += (_, _) =>
            {
                if (shield.Status == ShieldStatus.Active)
                {
                    _ = updater.UpdateIfDueAsync();
                }
            };
            return updater;
        });
        // Everything kept between runs lives in one database encrypted with a key held by Android
        // Keystore (CLAUDE.md rule 7, RNF-SEG-01). If it cannot be opened, Ciron still starts and
        // simply remembers nothing.
        var storage = OpenStorage();
        if (storage is not null)
        {
            services.AddSingleton(storage);
        }

        services.AddSingleton(_ => new Ciron.Personalization.PreferencesService(
            storage is null ? null : new Ciron.UI.Appearance.KeyValuePreferencesStore(storage.Settings)));
        services.AddSingleton(sp => Ciron.UI.Composition.ExtensionComposition.Create(
            storage,
            () => sp.GetService<ITunnelConnectorProvider>() is { } tunnel ? TunnelHttp.Create(tunnel) : null));
        services.AddSingleton<IShareService>(_ => new AndroidShareService(this));
        services.AddSingleton<IQrScanner>(_ => new Qr.AndroidQrScanner(this));
        services.AddSingleton<IExternalLinks>(_ => new Qr.AndroidExternalLinks(this));
        services.AddSingleton<Ciron.UI.Platform.IExternalOpener>(_ => new Platform.AndroidExternalOpener(this));
        services.AddSingleton(_ => new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
        services.AddSingleton(sp =>
        {
            var session = new BrowserSession(
                sp.GetRequiredService<IBrowserEngineFactory>(),
                sp.GetRequiredService<ShieldController>(),
                sp.GetRequiredService<AddressBarInterpreter>(),
                sp.GetService<IShieldNetworkConfigurator>(),
                sp.GetRequiredService<TrackerShield>(),
                new TorCheckIpSource(() => sp.GetService<ITunnelConnectorProvider>() is { } tunnel ? TunnelHttp.Create(tunnel) : null));
            storage?.Attach(session); // Restores per-site and network settings before the Shield starts.

            // Downloads go through the tunnel like every Ciron request (RF-NAV-08, rule 2/3).
            var downloadsDir = Path.Combine(FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "downloads");
            session.Downloads = new Ciron.Core.Downloads.DownloadManager(
                () => sp.GetService<ITunnelConnectorProvider>() is { } tunnel ? TunnelHttp.Create(tunnel) : null,
                downloadsDir);
            return session;
        });
        App.ServicesReady = sp => sp.GetRequiredService<TrackerListUpdater>();
        services.AddSingleton<IBrowserSurface>(sp => new AndroidBrowserSurface(sp.GetRequiredService<BrowserSession>().Tabs));
    }

    private CironStorage? OpenStorage()
    {
        var root = FilesDir?.AbsolutePath;
        if (root is null)
        {
            return null;
        }

        try
        {
            return new CironStorage(
                Path.Combine(root, "data", "ciron.db"),
                new AndroidKeystoreKeyProvider(Path.Combine(root, "keys")));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException
                                      or DllNotFoundException or Java.Lang.Exception or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("Ciron", "Encrypted storage is not available: " + e.GetType().Name);
            return null;
        }
    }

    // Only the major version of the installed WebView fills the uniform User-Agent, so the UA stays
    // coherent with the engine's real features. The fallback is a recent stable major.
    private int WebViewChromeMajor()
        => UniformProfile.ParseChromeMajor(WebViewCompat.GetCurrentWebViewPackage(this)?.VersionName, fallback: 140);
}
