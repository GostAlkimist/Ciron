using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Personalization;
using Ciron.Shield;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;

namespace Ciron.UI.Tests;

/// <summary>
/// The real MainView is loaded and laid out without a screen, with every panel opened once, so a
/// broken binding, style or resource fails here and not on the phone. Also RF-PER-01 ("se aplica
/// sin reiniciar") and RF-PER-07 for the settings that change Ciron's own interface.
/// </summary>
public class MainViewTests
{
    private sealed class World
    {
        public World()
        {
            var network = new FakeShieldNetwork();
            var shield = new ShieldController(network);
            Session = new BrowserSession(Factory, shield, new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            ViewModel = new MainViewModel(Session, surface: null, preferences: Preferences);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.Local(StartPage.BuildBlank())).GetAwaiter().GetResult());
            View = new MainView { DataContext = ViewModel };
            Window = new Window { Content = View, Width = 400, Height = 800 };
            Window.Show();
            HeadlessUi.Pump();
        }

        public FakeEngineFactory Factory { get; } = new();

        public PreferencesService Preferences { get; } = new();

        public BrowserSession Session { get; }

        public MainViewModel ViewModel { get; }

        public MainView View { get; }

        public Window Window { get; }
    }

    [Fact]
    public void Every_panel_opens_and_lays_out() => HeadlessUi.Run(() =>
    {
        var world = new World();
        var vm = world.ViewModel;

        vm.ToggleMenuCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsMenuOpen);

        vm.ToggleSettingsCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsSettingsOpen);
        Assert.False(vm.IsMenuOpen);
        Assert.Contains(world.View.GetVisualDescendants().OfType<ComboBox>(), c => c.IsEffectivelyVisible);

        vm.ToggleShieldPanelCommand.Execute(null);
        HeadlessUi.Pump();
        vm.ToggleTabListCommand.Execute(null);
        HeadlessUi.Pump();
        vm.ShowLinkVerdict("https://paypa1.example/");
        HeadlessUi.Pump();
        Assert.True(vm.IsLinkCheckOpen);
        Assert.False(vm.LinkCheck!.CanOpen);

        Assert.True(vm.HandleBack());
        Assert.False(vm.IsLinkCheckOpen);
        world.Window.Close();
    });

    [Fact]
    public void Appearance_settings_apply_at_once() => HeadlessUi.Run(() =>
    {
        var world = new World();
        var toolbar = world.View.FindControl<LayoutTransformControl>("ToolbarScale")!;

        world.Preferences.Update(p => p with
        {
            Theme = ThemeChoice.Dark,
            Toolbar = ToolbarPosition.Top,
            TextScale = 1.4,
            HighContrast = true,
            Accent = AccentChoice.Green,
        });
        HeadlessUi.Pump();

        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
        Assert.Equal(Dock.Top, DockPanel.GetDock(toolbar));
        Assert.NotNull(toolbar.LayoutTransform);
        Assert.Contains("highContrast", world.View.Classes);
        Assert.Equal(Appearance.PreferencesApplier.AccentColor(AccentChoice.Green), Application.Current.Resources["SystemAccentColor"]);

        world.Preferences.Reset();
        HeadlessUi.Pump();
        Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
        Assert.Equal(Dock.Bottom, DockPanel.GetDock(toolbar));
        Assert.Null(toolbar.LayoutTransform);
        Assert.DoesNotContain("highContrast", world.View.Classes);
        world.Window.Close();
    });

    [Fact]
    public void Interface_language_changes_without_restart() => HeadlessUi.Run(() =>
    {
        var culture = CultureInfo.CurrentUICulture;
        var world = new World();
        try
        {
            world.Preferences.Update(p => p with { Language = UiLanguage.English });
            HeadlessUi.Pump();
            Assert.Equal("Settings", world.ViewModel.SettingsName);
            Assert.Equal("Settings", world.ViewModel.Settings!.TitleText);

            world.Preferences.Update(p => p with { Language = UiLanguage.Spanish });
            HeadlessUi.Pump();
            Assert.Equal("Ajustes", world.ViewModel.SettingsName);
        }
        finally
        {
            world.Preferences.Reset();
            HeadlessUi.Pump();
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = null;
            world.Window.Close();
        }
    });

    [Fact]
    public void Settings_screen_edits_search_engines_and_home() => HeadlessUi.Run(() =>
    {
        var world = new World();
        var settings = world.ViewModel.Settings!;

        settings.NewEngineName = "Mi buscador";
        settings.NewEngineTemplate = "https://buscar.example/?q=%s";
        settings.NewEngineDefault = true;
        settings.AddSearchEngineCommand.Execute(null);
        HeadlessUi.Pump();

        Assert.Equal("Mi buscador", world.Preferences.Current.DefaultSearchEngine);
        Assert.Contains(settings.SearchEngines, e => e.Title == "Mi buscador" && e.IsDefault);
        world.Session.NavigateAsync("gatos").GetAwaiter().GetResult();
        Assert.Equal("buscar.example", world.Factory.Created[^1].Navigations[^1].Host);

        settings.NewEngineName = "Malo";
        settings.NewEngineTemplate = "http://malo.example/?q=%s";
        settings.AddSearchEngineCommand.Execute(null);
        Assert.DoesNotContain(world.Preferences.Current.SearchEngines, e => e.Name == "Malo");
        Assert.NotEqual(string.Empty, settings.Message);

        settings.HomeIndex = (int)HomePageKind.Url;
        settings.HomeUrl = "https://inicio.example/";
        settings.SaveHomeUrlCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(HomePageKind.Url, world.Preferences.Current.HomePage);

        settings.DataSaver = true;
        settings.DarkenPages = true;
        HeadlessUi.Pump();
        Assert.True(world.Session.DataSaver);
        Assert.True(world.Session.PageDarkening);
        world.Window.Close();
    });
}
