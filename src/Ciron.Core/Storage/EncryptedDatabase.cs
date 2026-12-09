using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ciron.Core.Storage;

/// <summary>
/// Gives the 32-byte key of the local database. Platforms keep it in the system key store
/// (Android Keystore, DPAPI, libsecret); it is never written in clear (RNF-SEG-01).
/// </summary>
public interface IDatabaseKeyProvider
{
    /// <summary>The key, created on first use. Always 32 bytes.</summary>
    byte[] GetOrCreateKey();

    /// <summary>Forgets the key ("Borrar todo", RF-FAV-03). The next call creates a new one.</summary>
    void DeleteKey();
}

/// <summary>The file exists but cannot be read with the key at hand.</summary>
public sealed class DatabaseKeyException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// Ciron's only persistent store (CLAUDE.md rule 7): one SQLite file encrypted with AES-256 in the
/// SQLCipher format (SQLite3 Multiple Ciphers). Without the key the file is noise. Deleted rows
/// are overwritten and temporary data stays in memory.
/// </summary>
public sealed class EncryptedDatabase : IDisposable
{
    private const int SchemaVersion = 2;

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly IDatabaseKeyProvider _keys;
    private SqliteConnection? _connection;

    // Explicit start-up of the native library: reflection-based discovery may be trimmed away on Android.
    static EncryptedDatabase() => SQLitePCL.Batteries_V2.Init();

    public EncryptedDatabase(string path, IDatabaseKeyProvider keys)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(keys);
        _path = path;
        _keys = keys;
    }

    public string Path => _path;

    /// <summary>True when the last <see cref="OpenOrReset"/> had to discard an unreadable file.</summary>
    public bool WasReset { get; private set; }

    /// <summary>Opens (creating if needed) with the key. Throws <see cref="DatabaseKeyException"/> on a key mismatch.</summary>
    public void Open()
    {
        lock (_gate)
        {
            if (_connection is not null)
            {
                return;
            }

            if (System.IO.Path.GetDirectoryName(_path) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            var key = _keys.GetOrCreateKey();
            if (key.Length != 32)
            {
                throw new InvalidOperationException("The database key must be 32 bytes.");
            }

            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _path,
                Pooling = false,
            }.ToString());
            try
            {
                connection.Open();
                Run(connection, "PRAGMA cipher = 'sqlcipher'");
                Run(connection, "PRAGMA legacy = 4");
                Run(connection, $"PRAGMA key = \"x'{Convert.ToHexString(key)}'\""); // Raw key: no password derivation needed.
                Run(connection, "PRAGMA secure_delete = ON");
                Run(connection, "PRAGMA temp_store = MEMORY");
                Run(connection, "PRAGMA foreign_keys = ON");
                Migrate(connection); // First real read: fails here when the key is wrong.
            }
            catch (SqliteException e) when (e.SqliteErrorCode == 26)
            {
                connection.Dispose();
                throw new DatabaseKeyException("The database cannot be read with the stored key.", e);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
            finally
            {
                Array.Clear(key);
            }

            _connection = connection;
        }
    }

    /// <summary>
    /// Opens the database; when the key no longer matches (the system key store was reset), the
    /// unreadable file is deleted and an empty one is created. Nothing can be recovered from such
    /// a file anyway, and Ciron must still start.
    /// </summary>
    public void OpenOrReset()
    {
        try
        {
            Open();
        }
        catch (DatabaseKeyException)
        {
            DeleteFiles();
            WasReset = true;
            Open();
        }
    }

    /// <summary>Deletes the file and the key and opens an empty database ("Borrar todo", RF-FAV-03).</summary>
    public void Destroy()
    {
        lock (_gate)
        {
            Close();
            DeleteFiles();
            _keys.DeleteKey();
            Open();
        }
    }

    public int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            using var command = Command(sql, parameters);
            return command.ExecuteNonQuery();
        }
    }

    public T? Scalar<T>(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            using var command = Command(sql, parameters);
            var value = command.ExecuteScalar();
            return value is null or DBNull ? default : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), CultureInfo.InvariantCulture);
        }
    }

    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_gate)
        {
            using var command = Command(sql, parameters);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read())
            {
                rows.Add(read(reader));
            }

            return rows;
        }
    }

    /// <summary>Runs several statements as one unit; everything is undone if any fails.</summary>
    public void InTransaction(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            Run(Connection, "BEGIN IMMEDIATE");
            try
            {
                work();
                Run(Connection, "COMMIT");
            }
            catch
            {
                Run(Connection, "ROLLBACK");
                throw;
            }
        }
    }

    public long LastInsertId() => Scalar<long>("SELECT last_insert_rowid()");

    public void Dispose()
    {
        lock (_gate)
        {
            Close();
        }
    }

    private SqliteConnection Connection => _connection ?? throw new InvalidOperationException("The database is not open.");

    private SqliteCommand Command(string sql, (string Name, object? Value)[] parameters)
    {
        var command = Connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Migrate(SqliteConnection connection)
    {
        long version;
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA user_version";
            version = (long)(command.ExecuteScalar() ?? 0L);
        }

        if (version >= SchemaVersion)
        {
            return;
        }

        if (version < 1)
        {
            Run(connection, """
            BEGIN;
            CREATE TABLE IF NOT EXISTS kv (
                key TEXT PRIMARY KEY NOT NULL,
                value TEXT NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS favorites (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                parent INTEGER REFERENCES favorites(id) ON DELETE CASCADE,
                is_folder INTEGER NOT NULL,
                title TEXT NOT NULL,
                url TEXT,
                position INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS favorites_parent ON favorites(parent, position);
            CREATE TABLE IF NOT EXISTS history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                url TEXT NOT NULL,
                title TEXT NOT NULL,
                visited INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS history_visited ON history(visited DESC);
            PRAGMA user_version = 1;
            COMMIT;
            """);
        }

        // v2 (P1.11): installed extensions (the verified package as it arrived) and their own data.
        Run(connection, """
            BEGIN;
            CREATE TABLE IF NOT EXISTS extensions (
                id TEXT PRIMARY KEY NOT NULL,
                package BLOB NOT NULL,
                developer INTEGER NOT NULL,
                enabled INTEGER NOT NULL,
                site_access INTEGER NOT NULL,
                sites TEXT NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS extension_data (
                extension TEXT NOT NULL,
                key TEXT NOT NULL,
                value TEXT NOT NULL,
                PRIMARY KEY (extension, key)
            ) WITHOUT ROWID;
            PRAGMA user_version = 2;
            COMMIT;
            """);
    }

    private void Close()
    {
        _connection?.Dispose();
        _connection = null;
    }

    private void DeleteFiles()
    {
        foreach (var suffix in new[] { string.Empty, "-journal", "-wal", "-shm" })
        {
            File.Delete(_path + suffix);
        }
    }
}
