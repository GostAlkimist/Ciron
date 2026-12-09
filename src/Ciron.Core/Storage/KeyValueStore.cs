namespace Ciron.Core.Storage;

/// <summary>Small named documents (preferences, per-site settings) inside the encrypted database.</summary>
public sealed class KeyValueStore(EncryptedDatabase database)
{
    public string? Get(string key)
        => database.Scalar<string>("SELECT value FROM kv WHERE key = $key", ("$key", key));

    public void Set(string key, string value)
        => database.Execute(
            "INSERT INTO kv(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
            ("$key", key),
            ("$value", value));

    public void Delete(string key) => database.Execute("DELETE FROM kv WHERE key = $key", ("$key", key));
}
