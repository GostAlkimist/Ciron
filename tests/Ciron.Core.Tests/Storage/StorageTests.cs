using System.Text;
using Ciron.Core.Favorites;
using Ciron.Core.History;
using Ciron.Core.Storage;

namespace Ciron.Core.Tests.Storage;

/// <summary>RNF-SEG-01, RF-FAV-01, RF-FAV-02 and the storage part of RF-FAV-03.</summary>
public sealed class StorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-tests-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryKeyProvider _keys = new();
    private readonly EncryptedDatabase _database;

    public StorageTests()
    {
        _database = new EncryptedDatabase(Path.Combine(_directory, "ciron.db"), _keys);
        _database.Open();
    }

    public void Dispose()
    {
        _database.Dispose();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void RNF_SEG_01_file_holds_no_readable_text_and_is_not_a_plain_sqlite_file()
    {
        var favorites = new FavoritesStore(_database);
        favorites.Add("Mi banco secreto", new Uri("https://banco-muy-privado.example/cuenta"));
        new KeyValueStore(_database).Set("nota", "valor-confidencial-123");
        _database.Dispose();

        var bytes = File.ReadAllBytes(_database.Path);
        var text = Encoding.Latin1.GetString(bytes);

        Assert.DoesNotContain("SQLite format 3", text, StringComparison.Ordinal);
        Assert.DoesNotContain("banco-muy-privado", text, StringComparison.Ordinal);
        Assert.DoesNotContain("valor-confidencial", text, StringComparison.Ordinal);
        Assert.DoesNotContain("favorites", text, StringComparison.Ordinal); // Not even the table names.
        Assert.DoesNotContain("banco-muy-privado", Encoding.Unicode.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void RNF_SEG_01_database_cannot_be_opened_without_the_key_or_with_another_key()
    {
        new KeyValueStore(_database).Set("a", "b");
        _database.Dispose();

        using var other = new EncryptedDatabase(_database.Path, new InMemoryKeyProvider());
        Assert.Throws<DatabaseKeyException>(other.Open);

        // A plain SQLite reader (no key at all) cannot read it either.
        using var plain = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_database.Path};Pooling=False");
        plain.Open();
        using var command = plain.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master";
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteScalar());
    }

    [Fact]
    public void Data_survives_reopening_with_the_same_key()
    {
        new KeyValueStore(_database).Set("a", "b");
        _database.Dispose();

        using var again = new EncryptedDatabase(_database.Path, _keys);
        again.Open();

        Assert.Equal("b", new KeyValueStore(again).Get("a"));
        Assert.Equal(1, _keys.Created);
    }

    [Fact]
    public void Lost_key_resets_to_an_empty_database_instead_of_failing_to_start()
    {
        new KeyValueStore(_database).Set("a", "b");
        _database.Dispose();

        using var again = new EncryptedDatabase(_database.Path, new InMemoryKeyProvider());
        again.OpenOrReset();

        Assert.True(again.WasReset);
        Assert.Null(new KeyValueStore(again).Get("a"));
    }

    [Fact]
    public void RF_FAV_03_destroy_leaves_an_empty_database_with_a_new_key()
    {
        var favorites = new FavoritesStore(_database);
        favorites.Add("X", new Uri("https://x.example/"));
        var history = new HistoryStore(_database) { Enabled = true };
        history.Record(new Uri("https://x.example/"), "X");
        var oldKey = _keys.GetOrCreateKey();

        _database.Destroy();

        Assert.Empty(favorites.All());
        Assert.Equal(0, history.Count);
        Assert.False(new HistoryStore(_database).Enabled);
        Assert.NotEqual(oldKey, _keys.GetOrCreateKey());
    }

    [Fact]
    public void RF_FAV_01_favorites_can_be_saved_edited_organized_and_deleted()
    {
        var store = new FavoritesStore(_database);
        var folder = store.AddFolder("Lecturas");
        var inner = store.AddFolder("Ciencia", folder.Id);
        var wiki = store.Add("Wikipedia", new Uri("https://es.wikipedia.org/"));
        var news = store.Add(string.Empty, new Uri("https://diario.example/nota"), folder.Id);

        Assert.Equal("diario.example", news.Title);
        Assert.Equal([folder.Id, wiki.Id], store.List().Select(f => f.Id));
        Assert.True(store.Edit(wiki.Id, "La enciclopedia", new Uri("https://www.wikipedia.org/")));
        Assert.Equal("La enciclopedia", store.Get(wiki.Id)!.Title);
        Assert.Equal(wiki.Id, store.FindByUri(new Uri("https://www.wikipedia.org/"))!.Id);

        Assert.True(store.Move(wiki.Id, inner.Id));
        Assert.Equal(inner.Id, store.Get(wiki.Id)!.ParentId);
        Assert.False(store.Move(folder.Id, inner.Id)); // A folder cannot go inside itself.
        Assert.False(store.Move(wiki.Id, news.Id));    // Nor inside something that is not a folder.

        Assert.True(store.Delete(folder.Id));            // Deletes everything inside.
        Assert.Empty(store.All());
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("about:blank")]
    public void Favorites_accept_only_web_addresses(string address)
    {
        var store = new FavoritesStore(_database);
        Assert.Throws<ArgumentException>(() => store.Add("x", new Uri(address)));
    }

    [Fact]
    public void RF_FAV_02_history_is_off_by_default_and_records_nothing()
    {
        var history = new HistoryStore(_database);

        history.Record(new Uri("https://sitio.example/"), "Sitio");

        Assert.False(history.Enabled);
        Assert.Equal(0, history.Count);
    }

    [Fact]
    public void History_when_enabled_records_visits_and_turning_it_off_deletes_them()
    {
        var history = new HistoryStore(_database) { Enabled = true };
        history.Record(new Uri("https://uno.example/"), "Uno");
        history.Record(new Uri("https://dos.example/a_b"), "Dos 100%");
        history.Record(new Uri("https://dos.example/a_b"), "Dos 100%"); // Reload: same visit.
        history.Record(new Uri("about:blank"), "inicio");
        history.Record(new Uri("http://viejo.example/"), "no https");

        Assert.Equal(2, history.Count);
        Assert.Equal("Dos 100%", history.Recent()[0].Title);
        Assert.Single(history.Recent(search: "uno"));
        Assert.Single(history.Recent(search: "100%"));
        Assert.Empty(history.Recent(search: "a%b"));
        Assert.True(new HistoryStore(_database).Enabled); // The choice is remembered.

        history.Enabled = false;

        Assert.Equal(0, history.Count);
        Assert.False(new HistoryStore(_database).Enabled);
    }

    [Fact]
    public void History_single_entries_can_be_deleted()
    {
        var history = new HistoryStore(_database) { Enabled = true };
        history.Record(new Uri("https://uno.example/"), "Uno");
        history.Record(new Uri("https://dos.example/"), "Dos");

        Assert.True(history.Delete(history.Recent()[0].Id));

        Assert.Equal("Uno", Assert.Single(history.Recent()).Title);
    }
}

/// <summary>Settings kept between runs and "Borrar todo" at session level (RF-FAV-03, CU-07).</summary>
public sealed class SessionPersistenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-tests-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryKeyProvider _keys = new();
    private readonly EncryptedDatabase _database;

    public SessionPersistenceTests()
    {
        _database = new EncryptedDatabase(Path.Combine(_directory, "ciron.db"), _keys);
        _database.Open();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _database.Dispose();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class World
    {
        public World(EncryptedDatabase database)
        {
            Session = new Ciron.Core.BrowserSession(
                Factory,
                new Ciron.Shield.ShieldController(Network),
                new Ciron.Core.Navigation.AddressBarInterpreter(Ciron.Core.Navigation.SearchEngine.ProvisionalDefault),
                Configurator)
            {
                History = new HistoryStore(database),
            };
            Persistence = new SessionPersistence(new KeyValueStore(database), Session);
            Persistence.Restore();
        }

        public FakeEngineFactory Factory { get; } = new();

        public FakeShieldNetwork Network { get; } = new();

        public FakeNetworkConfigurator Configurator { get; } = new();

        public Ciron.Core.BrowserSession Session { get; }

        public SessionPersistence Persistence { get; }

        public async Task StartAsync(CancellationToken token)
        {
            Network.CompleteStart();
            Assert.True(await Session.StartAsync(new Uri("https://inicio.example/"), token));
        }
    }

    [Fact]
    public void Site_settings_survive_a_restart()
    {
        var first = new World(_database);
        first.Session.Permissions.Set(new Uri("https://mapa.example/"), Ciron.Engine.SitePermission.Location, granted: true);
        first.Session.SiteShield.SetRelaxed(new Uri("https://tienda.example/"), relaxed: true);

        var second = new World(_database);

        Assert.True(second.Session.Permissions.IsGranted(new Uri("https://mapa.example/x"), Ciron.Engine.SitePermission.Location));
        Assert.False(second.Session.Permissions.IsGranted(new Uri("https://mapa.example/x"), Ciron.Engine.SitePermission.Camera));
        Assert.True(second.Session.SiteShield.IsRelaxed("tienda.example"));
    }

    [Fact]
    public async Task Own_proxy_is_restored_but_reduced_level_never_is()
    {
        var proxy = new Ciron.Shield.Network.ProxySettings(Ciron.Shield.Network.ProxyKind.Socks5, "proxy.example", 1080, "u", "p");
        var first = new World(_database);
        await first.StartAsync(Token);
        first.Network.Reset();
        first.Network.CompleteStart();
        Assert.True(await first.Session.ChangeNetworkAsync(new(Ciron.Shield.Network.ShieldLevel.Standard, proxy), Token));

        var second = new World(_database);
        Assert.Equal(Ciron.Shield.Network.ShieldLevel.Standard, second.Session.NetworkSettings!.Level);
        Assert.Equal(proxy, second.Session.NetworkSettings.Proxy);

        await second.StartAsync(Token);
        second.Network.Reset();
        second.Network.CompleteStart();
        Assert.True(await second.Session.ChangeNetworkAsync(new(Ciron.Shield.Network.ShieldLevel.Reduced), Token));

        var third = new World(_database);
        Assert.Equal(Ciron.Shield.Network.ShieldLevel.Maximum, third.Session.NetworkSettings!.Level);
    }

    [Fact]
    public async Task History_records_successful_pages_only_when_enabled()
    {
        var world = new World(_database);
        await world.StartAsync(Token);
        var engine = world.Factory.Created[^1];

        engine.RaiseNavigationCompleted(new Uri("https://uno.example/"));
        Assert.Equal(0, world.Session.History!.Count);

        world.Session.History.Enabled = true;
        engine.Title = "Dos";
        engine.RaiseNavigationCompleted(new Uri("https://dos.example/"));
        engine.RaiseNavigationCompleted(new Uri("https://caida.example/"), success: false, Ciron.Engine.NavigationFailure.Network);

        var entry = Assert.Single(world.Session.History.Recent());
        Assert.Equal("Dos", entry.Title);
    }

    [Fact]
    public async Task RF_FAV_03_erase_everything_leaves_ciron_as_freshly_installed()
    {
        var world = new World(_database);
        var favorites = new FavoritesStore(_database);
        world.Session.Erasing += (_, _) =>
        {
            _database.Destroy();
            world.Session.History!.ResetToDefaults();
        };
        await world.StartAsync(Token);
        world.Session.History!.Enabled = true;
        world.Factory.Created[^1].RaiseNavigationCompleted(new Uri("https://uno.example/"));
        favorites.Add("Uno", new Uri("https://uno.example/"));
        world.Session.Permissions.Set(new Uri("https://mapa.example/"), Ciron.Engine.SitePermission.Location, granted: true);
        world.Session.SiteShield.SetRelaxed(new Uri("https://tienda.example/"), relaxed: true);
        world.Session.DataSaver = true;
        var deletesBefore = world.Factory.DeleteAllCalls.Count;

        await world.Session.EraseEverythingAsync(Token);

        Assert.Empty(favorites.All());
        Assert.False(world.Session.History.Enabled);
        Assert.Equal(0, world.Session.History.Count);
        Assert.False(world.Session.Permissions.IsGranted(new Uri("https://mapa.example/"), Ciron.Engine.SitePermission.Location));
        Assert.False(world.Session.SiteShield.IsRelaxed("tienda.example"));
        Assert.False(world.Session.DataSaver);
        Assert.True(world.Factory.DeleteAllCalls.Count > deletesBefore);
        Assert.Single(world.Session.Tabs.Tabs); // A fresh home tab.

        var restarted = new World(_database);
        Assert.False(restarted.Session.Permissions.IsGranted(new Uri("https://mapa.example/"), Ciron.Engine.SitePermission.Location));
        Assert.False(restarted.Session.SiteShield.IsRelaxed("tienda.example"));
    }
}
