using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Personalization;
using Ciron.Shield;
using Ciron.UI.Appearance;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;
using Avalonia.Controls;

namespace Ciron.UI.Tests;

/// <summary>
/// End-to-end flows a person of any level does from the real screen: search a word, open a web
/// address, work with tabs, and be warned before a risky link. Each flow drives the screen the
/// way a tap would, so a broken command or wiring fails here, not on the phone.
/// </summary>
public class FunctionalityTests
{
    private sealed class World : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-func-" + Guid.NewGuid().ToString("N"));

        public World()
        {
            Storage = new CironStorage(Path.Combine(_directory, "ciron.db"), new InMemoryKeyProvider());
            Preferences = new PreferencesService(new KeyValuePreferencesStore(Storage.Settings));
            var network = new FakeShieldNetwork();
            Session = new BrowserSession(Factory, new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            Storage.Attach(Session);
            ViewModel = new MainViewModel(Session, surface: null, preferences: Preferences, storage: Storage);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.Local(StartPage.BuildBlank())).GetAwaiter().GetResult());
            Window = new Window { Content = new MainView { DataContext = ViewModel }, Width = 400, Height = 800 };
            Window.Show();
            HeadlessUi.Pump();
        }

        public FakeEngineFactory Factory { get; } = new();

        public CironStorage Storage { get; }

        public PreferencesService Preferences { get; }

        public BrowserSession Session { get; }

        public MainViewModel ViewModel { get; }

        public Window Window { get; }

        public void Dispose()
        {
            Window.Close();
            Storage.Dispose();
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void A_plain_word_is_searched_and_a_web_address_is_opened() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;
        Assert.True(vm.CanBrowse); // Nothing navigates before the Shield is active.

        // A person types a word and presses Go: it goes to the default search engine.
        vm.AddressText = "gatos bonitos";
        vm.NavigateCommand.Execute(null);
        HeadlessUi.Pump();
        var searchHost = world.Factory.Created[^1].Navigations[^1].Host;
        Assert.Contains(".", searchHost); // a real host, not the raw words
        Assert.DoesNotContain(" ", searchHost);

        // A person types a full address: it goes there.
        vm.AddressText = "https://ejemplo.example/pagina";
        vm.NavigateCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal("ejemplo.example", world.Factory.Created[^1].Navigations[^1].Host);
    });

    [Fact]
    public void Tabs_open_switch_and_close() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        vm.ToggleTabListCommand.Execute(null);
        HeadlessUi.Pump();
        var before = vm.Tabs.Count;

        vm.NewTabCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(before + 1, vm.Tabs.Count);

        var opened = vm.Tabs[^1];
        vm.SelectTabCommand.Execute(opened);
        HeadlessUi.Pump();
        Assert.True(opened.IsActive);

        vm.CloseTabCommand.Execute(opened);
        HeadlessUi.Pump();
        Assert.Equal(before, vm.Tabs.Count);
    });

    [Fact]
    public void A_risky_link_is_shown_before_it_opens() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        // A look-alike ("paypa1") must not open silently: the verdict screen appears and
        // does not offer a one-tap open.
        vm.ShowLinkVerdict("https://paypa1.example/login");
        HeadlessUi.Pump();
        Assert.True(vm.IsLinkCheckOpen);
        Assert.NotNull(vm.LinkCheck);
        Assert.False(vm.LinkCheck!.CanOpen);

        // Back gets out of the verdict without navigating.
        Assert.True(vm.HandleBack());
        Assert.False(vm.IsLinkCheckOpen);
    });

    [Fact]
    public void The_toolbar_hides_when_scrolling_down_and_returns_on_scroll_up() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        // A page is open, so there is an active engine that can report scrolling.
        vm.AddressText = "https://ejemplo.example/pagina";
        vm.NavigateCommand.Execute(null);
        HeadlessUi.Pump();
        var engine = (FakeBrowserEngine)world.Session.Tabs.Active!.Engine;

        Assert.False(vm.ToolbarCollapsed); // starts in view

        engine.Scroll(400); // reading down
        HeadlessUi.Pump();
        Assert.True(vm.ToolbarCollapsed); // out of the way

        engine.Scroll(200); // scrolling back up
        HeadlessUi.Pump();
        Assert.False(vm.ToolbarCollapsed); // back in view

        engine.Scroll(500); // down again
        HeadlessUi.Pump();
        Assert.True(vm.ToolbarCollapsed);

        engine.Scroll(0); // at the very top it always shows
        HeadlessUi.Pump();
        Assert.False(vm.ToolbarCollapsed);
    });

    [Fact]
    public void Changing_the_default_search_engine_sends_later_searches_there() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        // A plain word first goes to the default engine (DuckDuckGo).
        vm.AddressText = "gatos";
        vm.NavigateCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Contains("duckduckgo", world.Factory.Created[^1].Navigations[^1].Host);

        // The person opens settings and makes another engine the default, as a tap would.
        var settings = vm.Settings!;
        var startpage = settings.SearchEngines.First(e => e.Title == "Startpage");
        Assert.True(startpage.CanUse);
        startpage.UseCommand.Execute(null);
        HeadlessUi.Pump(); // lets Change/Load and the posted ApplyPreferences run

        // Now the same kind of search goes to the newly chosen engine.
        vm.AddressText = "gatos";
        vm.NavigateCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Contains("startpage", world.Factory.Created[^1].Navigations[^1].Host);
    });
}
