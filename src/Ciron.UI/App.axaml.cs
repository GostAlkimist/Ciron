using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Ciron.UI;

public partial class App : Application
{
    /// <summary>Application-wide service provider (MVVM services are injected, never created in views).</summary>
    public IServiceProvider Services { get; private set; } = default!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = ConfigureServices();

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow
                {
                    DataContext = Services.GetRequiredService<MainViewModel>(),
                };
                break;
            case IActivityApplicationLifetime activity:
                activity.MainViewFactory = () => new MainView
                {
                    DataContext = Services.GetRequiredService<MainViewModel>(),
                };
                break;
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = new MainView
                {
                    DataContext = Services.GetRequiredService<MainViewModel>(),
                };
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddTransient<MainViewModel>();
        return services.BuildServiceProvider();
    }
}
