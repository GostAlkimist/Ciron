using Ciron.Core.Storage;

namespace Ciron.Core.History;

public sealed record HistoryEntry(long Id, Uri Uri, string Title, DateTimeOffset Visited);

/// <summary>
/// Browsing history (RF-FAV-02): off by default. When the user turns it on, visits are kept only
/// in the encrypted local database. Turning it off deletes what was kept.
/// </summary>
public sealed class HistoryStore
{
    public const int MaxEntries = 5000;

    private const string EnabledKey = "history.enabled";

    private readonly EncryptedDatabase _database;
    private readonly KeyValueStore _settings;
    private readonly TimeProvider _time;
    private bool _enabled;

    public HistoryStore(EncryptedDatabase database, TimeProvider? time = null)
    {
        _database = database;
        _settings = new KeyValueStore(database);
        _time = time ?? TimeProvider.System;
        _enabled = _settings.Get(EnabledKey) == "1";
    }

    public event EventHandler? Changed;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            if (value)
            {
                _settings.Set(EnabledKey, "1");
            }
            else
            {
                _settings.Delete(EnabledKey);
                _database.Execute("DELETE FROM history");
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Records a visit. Does nothing while history is off, and never records Ciron's own pages.</summary>
    public void Record(Uri? uri, string? title)
    {
        if (!_enabled || uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        var now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var text = string.IsNullOrWhiteSpace(title) ? uri.Host : title.Trim();
        text = text.Length > 300 ? text[..300] : text;
        _database.InTransaction(() =>
        {
            // A reload or a quick return to the same page is one visit, not several.
            var last = _database.Query(
                "SELECT id, url FROM history ORDER BY visited DESC, id DESC LIMIT 1",
                r => (Id: r.GetInt64(0), Url: r.GetString(1))).FirstOrDefault();
            if (last.Url == uri.AbsoluteUri)
            {
                _database.Execute("UPDATE history SET visited = $now, title = $title WHERE id = $id", ("$now", now), ("$title", text), ("$id", last.Id));
            }
            else
            {
                _database.Execute(
                    "INSERT INTO history(url, title, visited) VALUES($url, $title, $now)",
                    ("$url", uri.AbsoluteUri),
                    ("$title", text),
                    ("$now", now));
                _database.Execute(
                    "DELETE FROM history WHERE id NOT IN (SELECT id FROM history ORDER BY visited DESC, id DESC LIMIT $max)",
                    ("$max", MaxEntries));
            }
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<HistoryEntry> Recent(int limit = 200, string? search = null)
    {
        var filter = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        return _database.Query(
            """
            SELECT id, url, title, visited FROM history
            WHERE $filter IS NULL OR url LIKE $filter ESCAPE '\' OR title LIKE $filter ESCAPE '\'
            ORDER BY visited DESC, id DESC LIMIT $limit
            """,
            r => new HistoryEntry(r.GetInt64(0), new Uri(r.GetString(1)), r.GetString(2), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3))),
            ("$filter", filter),
            ("$limit", Math.Clamp(limit, 1, MaxEntries)));
    }

    public int Count => _database.Scalar<int>("SELECT COUNT(*) FROM history");

    public bool Delete(long id)
    {
        var deleted = _database.Execute("DELETE FROM history WHERE id = $id", ("$id", id)) > 0;
        if (deleted)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return deleted;
    }

    public void Clear()
    {
        _database.Execute("DELETE FROM history");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After "Borrar todo": back to the state of a fresh install (off, empty).</summary>
    public void ResetToDefaults()
    {
        _enabled = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
