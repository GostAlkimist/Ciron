using Ciron.Core.Storage;

namespace Ciron.Core.Favorites;

/// <summary>A favorite or a folder of favorites. Root items have no parent.</summary>
public sealed record Favorite(long Id, long? ParentId, bool IsFolder, string Title, Uri? Uri, int Position);

/// <summary>
/// Favorites with folders, kept in the encrypted database (RF-FAV-01). Nothing here is sent
/// anywhere: no icons are fetched and no address is checked online.
/// </summary>
public sealed class FavoritesStore(EncryptedDatabase database)
{
    public const int MaxTitleLength = 200;

    public event EventHandler? Changed;

    public Favorite AddFolder(string title, long? parentId = null)
        => Insert(parentId, isFolder: true, Clean(title), uri: null);

    /// <summary>Adds a favorite. Only web addresses are accepted.</summary>
    public Favorite Add(string title, Uri uri, long? parentId = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        RequireWeb(uri);
        return Insert(parentId, isFolder: false, Clean(string.IsNullOrWhiteSpace(title) ? uri.Host : title), uri);
    }

    public Favorite? Get(long id)
        => database.Query("SELECT id, parent, is_folder, title, url, position FROM favorites WHERE id = $id", Read, ("$id", id)).FirstOrDefault();

    /// <summary>Items directly inside a folder (or at the root), folders first, in their order.</summary>
    public IReadOnlyList<Favorite> List(long? parentId = null)
        => database.Query(
            "SELECT id, parent, is_folder, title, url, position FROM favorites WHERE parent IS $parent ORDER BY is_folder DESC, position, id",
            Read,
            ("$parent", parentId));

    public IReadOnlyList<Favorite> All()
        => database.Query("SELECT id, parent, is_folder, title, url, position FROM favorites ORDER BY parent, position, id", Read);

    public Favorite? FindByUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return database.Query(
            "SELECT id, parent, is_folder, title, url, position FROM favorites WHERE url = $url LIMIT 1",
            Read,
            ("$url", uri.AbsoluteUri)).FirstOrDefault();
    }

    /// <summary>Changes the title and, for a favorite, the address.</summary>
    public bool Edit(long id, string title, Uri? uri = null)
    {
        if (Get(id) is not { } item)
        {
            return false;
        }

        if (!item.IsFolder && uri is not null)
        {
            RequireWeb(uri);
        }

        database.Execute(
            "UPDATE favorites SET title = $title, url = $url WHERE id = $id",
            ("$title", Clean(title)),
            ("$url", item.IsFolder ? null : (uri ?? item.Uri)?.AbsoluteUri),
            ("$id", id));
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Moves an item to another folder (null = root). A folder cannot go inside itself.</summary>
    public bool Move(long id, long? newParentId)
    {
        if (Get(id) is not { } item || (newParentId is { } target && Get(target) is not { IsFolder: true }))
        {
            return false;
        }

        for (var ancestor = newParentId; ancestor is { } current; ancestor = Get(current)?.ParentId)
        {
            if (current == item.Id)
            {
                return false;
            }
        }

        database.Execute(
            "UPDATE favorites SET parent = $parent, position = $position WHERE id = $id",
            ("$parent", newParentId),
            ("$position", NextPosition(newParentId)),
            ("$id", id));
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Deletes a favorite, or a folder with everything inside.</summary>
    public bool Delete(long id)
    {
        var deleted = database.Execute("DELETE FROM favorites WHERE id = $id", ("$id", id)) > 0;
        if (deleted)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return deleted;
    }

    public void Clear()
    {
        database.Execute("DELETE FROM favorites");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Tells listeners that the store was emptied from outside ("Borrar todo").</summary>
    public void NotifyErased() => Changed?.Invoke(this, EventArgs.Empty);

    private Favorite Insert(long? parentId, bool isFolder, string title, Uri? uri)
    {
        if (parentId is { } parent && Get(parent) is not { IsFolder: true })
        {
            throw new ArgumentException("The parent is not a folder.", nameof(parentId));
        }

        Favorite? created = null;
        database.InTransaction(() =>
        {
            var position = NextPosition(parentId);
            database.Execute(
                "INSERT INTO favorites(parent, is_folder, title, url, position) VALUES($parent, $folder, $title, $url, $position)",
                ("$parent", parentId),
                ("$folder", isFolder ? 1 : 0),
                ("$title", title),
                ("$url", uri?.AbsoluteUri),
                ("$position", position));
            created = new Favorite(database.LastInsertId(), parentId, isFolder, title, uri, position);
        });
        Changed?.Invoke(this, EventArgs.Empty);
        return created!;
    }

    private int NextPosition(long? parentId)
        => database.Scalar<int>("SELECT COALESCE(MAX(position), -1) + 1 FROM favorites WHERE parent IS $parent", ("$parent", parentId));

    private static string Clean(string? title)
    {
        var value = (title ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException("A title is required.", nameof(title));
        }

        return value.Length > MaxTitleLength ? value[..MaxTitleLength] : value;
    }

    private static void RequireWeb(Uri uri)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("Only web addresses can be favorites.", nameof(uri));
        }
    }

    private static Favorite Read(Microsoft.Data.Sqlite.SqliteDataReader reader)
        => new(
            reader.GetInt64(0),
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            reader.GetInt64(2) != 0,
            reader.GetString(3),
            reader.IsDBNull(4) ? null : new Uri(reader.GetString(4)),
            reader.GetInt32(5));
}
