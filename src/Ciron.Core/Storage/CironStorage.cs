using Ciron.Core.Favorites;
using Ciron.Core.History;

namespace Ciron.Core.Storage;

/// <summary>
/// Everything Ciron keeps between runs, in one encrypted database (CLAUDE.md rule 7): settings,
/// favorites and, if the user turned it on, history.
/// </summary>
public sealed class CironStorage : IDisposable
{
    public CironStorage(string path, IDatabaseKeyProvider keys)
    {
        Database = new EncryptedDatabase(path, keys);
        Database.OpenOrReset();
        Settings = new KeyValueStore(Database);
        Favorites = new FavoritesStore(Database);
        History = new HistoryStore(Database);
    }

    public EncryptedDatabase Database { get; }

    public KeyValueStore Settings { get; }

    public FavoritesStore Favorites { get; }

    public HistoryStore History { get; }

    /// <summary>
    /// Connects the session to the store: restores per-site and network settings, records history
    /// when enabled and erases the whole database on "Borrar todo" (RF-FAV-03). Call before the
    /// Shield starts.
    /// </summary>
    public void Attach(BrowserSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.History = History;
        new SessionPersistence(Settings, session).Restore();
        session.Erasing += (_, _) =>
        {
            Database.Destroy();
            History.ResetToDefaults();
            Favorites.NotifyErased();
        };
    }

    public void Dispose() => Database.Dispose();
}
