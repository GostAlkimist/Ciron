using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Ciron.Core;
using Ciron.UI.Platform;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Ciron.UI;

public partial class App : Application
{
    /// <summary>Application-wide service provider (MVVM services are injected, never created in views).</summary>
    public IServiceProvider Services { get; private set; } = default!;

    /// <summary>
    /// Set by the platform project before start-up to register its implementations
    /// (engine, surface, protected network). Desktop leaves it empty until Fase 2.
    /// </summary>
    public static Action<IServiceCollection>? RegisterPlatformServices { get; set; }

    /// <summary>Called once the services exist, so a platform can start its background services.</summary>
    public static Action<IServiceProvider>? ServicesReady { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = ConfigureServices();
        ServicesReady?.Invoke(Services);
        var mainViewModel = Services.GetRequiredService<MainViewModel>();

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow
                {
                    DataContext = mainViewModel,
                };
                break;
            case IActivityApplicationLifetime activity:
                activity.MainViewFactory = () => new MainView
                {
                    DataContext = mainViewModel,
                };
                break;
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = new MainView
                {
                    DataContext = mainViewModel,
                };
                break;
        }

        base.OnFrameworkInitializationCompleted();
        _ = mainViewModel.StartAsync();
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        RegisterPlatformServices?.Invoke(services);
        services.AddSingleton<MainViewModel>(sp => new MainViewModel(
            sp.GetService<BrowserSession>(),
            sp.GetService<IBrowserSurface>(),
            sp.GetService<IShareService>(),
            sp.GetService<IQrScanner>(),
            sp.GetService<IExternalLinks>(),
            sp.GetService<Ciron.Personalization.PreferencesService>(),
            sp.GetService<Ciron.Core.Storage.CironStorage>(),
            sp.GetService<ExtensionServices>(),
            sp.GetService<Ciron.Shield.Updates.WebViewAdvice>(),
            sp.GetService<Ciron.UI.Platform.IExternalOpener>()));
        return services.BuildServiceProvider();
    }
}
