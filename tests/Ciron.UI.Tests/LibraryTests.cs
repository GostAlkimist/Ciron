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

/// <summary>Favorites, history and "Borrar todo" through the real screen and the real encrypted store (RF-FAV-01..03).</summary>
public class LibraryTests
{
    private sealed class World : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-ui-" + Guid.NewGuid().ToString("N"));

        public World()
        {
            Storage = new CironStorage(Path.Combine(_directory, "ciron.db"), new InMemoryKeyProvider());
            Preferences = new PreferencesService(new KeyValuePreferencesStore(Storage.Settings));
            var network = new FakeShieldNetwork();
            Session = new BrowserSession(Factory, new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            Storage.Attach(Session);
            ViewModel = new MainViewModel(Session, surface: null, preferences: Preferences, storage: Storage);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.At(new Uri("https://diario.example/nota?utm_source=x"))).GetAwaiter().GetResult());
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
    public void Favorites_save_the_page_organize_in_folders_and_open() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;
        var favorites = vm.Favorites!;
        world.Factory.Created[^1].Title = "La nota";

        vm.ToggleFavoritesCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsFavoritesOpen);

        favorites.AddPageCommand.Execute(null);
        var saved = Assert.Single(world.Storage.Favorites.All());
        Assert.Equal("La nota", saved.Title);
        Assert.Equal("https://diario.example/nota", saved.Uri!.AbsoluteUri); // Saved without tracking parameters.

        favorites.NewFolderName = "Prensa";
        favorites.NewFolderCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(2, favorites.Items.Count);

        favorites.Items.Single(i => !i.Favorite.IsFolder).MoveCommand.Execute(null);
        favorites.Items.Single(i => i.Favorite.IsFolder).OpenCommand.Execute(null);
        favorites.MoveHereCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal("La nota", Assert.Single(favorites.Items).Title);
        Assert.True(favorites.CanGoUp);

        favorites.Items[0].EditCommand.Execute(null);
        favorites.EditTitle = "Nota guardada";
        favorites.SaveEditCommand.Execute(null);
        Assert.Equal("Nota guardada", world.Storage.Favorites.Get(saved.Id)!.Title);

        var tabs = world.Session.Tabs.Tabs.Count;
        favorites.Items[0].OpenCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(tabs + 1, world.Session.Tabs.Tabs.Count);
        Assert.False(vm.IsFavoritesOpen);
    });

    [Fact]
    public void History_is_off_until_enabled_in_its_screen() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;
        var engine = world.Factory.Created[^1];
        engine.RaiseNavigationCompleted(new Uri("https://uno.example/"));

        vm.ToggleHistoryCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.False(vm.History!.Enabled);
        Assert.True(vm.History.IsEmpty);

        vm.History.Enabled = true;
        engine.Title = "Dos";
        engine.RaiseNavigationCompleted(new Uri("https://dos.example/"));
        vm.History.Refresh();
        HeadlessUi.Pump();
        Assert.Equal("Dos", Assert.Single(vm.History.Items).Title);

        vm.History.Enabled = false;
        Assert.True(vm.History.IsEmpty);
        Assert.Equal(0, world.Storage.History.Count);
    });

    [Fact]
    public void Preferences_are_kept_in_the_encrypted_store() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        world.Preferences.Update(p => p with { Toolbar = ToolbarPosition.Top, DataSaver = true });
        HeadlessUi.Pump();

        var reopened = new PreferencesService(new KeyValuePreferencesStore(world.Storage.Settings));

        Assert.Equal(ToolbarPosition.Top, reopened.Current.Toolbar);
        Assert.True(reopened.Current.DataSaver);
        world.Preferences.Reset();
        HeadlessUi.Pump();
    });

    [Fact]
    public void RF_FAV_03_erase_everything_asks_first_and_leaves_a_fresh_install() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;
        world.Storage.Favorites.Add("X", new Uri("https://x.example/"));
        world.Storage.History.Enabled = true;
        world.Factory.Created[^1].RaiseNavigationCompleted(new Uri("https://x.example/"));
        world.Preferences.Update(p => p with { Toolbar = ToolbarPosition.Top, HighContrast = true });
        world.Session.SiteShield.SetRelaxed(new Uri("https://x.example/"), relaxed: true);
        HeadlessUi.Pump();

        vm.ToggleSettingsCommand.Execute(null);
        vm.AskEraseCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsEraseConfirmOpen);
        Assert.Single(world.Storage.Favorites.All()); // Nothing happens before the confirmation.

        vm.CancelEraseCommand.Execute(null);
        Assert.Single(world.Storage.Favorites.All());

        vm.AskEraseCommand.Execute(null);
        vm.EraseEverythingCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        HeadlessUi.Pump();

        Assert.Empty(world.Storage.Favorites.All());
        Assert.False(world.Storage.History.Enabled);
        Assert.Equal(0, world.Storage.History.Count);
        Assert.False(world.Session.SiteShield.IsRelaxed("x.example"));
        Assert.Equal(PreferencesService.Serialize(UserPreferences.Default), PreferencesService.Serialize(world.Preferences.Current));
        Assert.Null(world.Storage.Settings.Get("preferences"));
        Assert.False(vm.HighContrast);
        Assert.False(vm.IsSettingsOpen);
        Assert.Single(world.Session.Tabs.Tabs);
    });
}
