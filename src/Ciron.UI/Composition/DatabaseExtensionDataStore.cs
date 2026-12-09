using Ciron.Core.Storage;
using Ciron.Extensions.Runtime;

namespace Ciron.UI.Composition;

/// <summary>Each extension's storage.local in the encrypted database (CLAUDE.md rule 7).</summary>
public sealed class DatabaseExtensionDataStore(EncryptedDatabase database) : IExtensionDataStore
{
    public IReadOnlyDictionary<string, string> Load(string extensionId)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in database.Query(
                     "SELECT key, value FROM extension_data WHERE extension = $id",
                     r => (r.GetString(0), r.GetString(1)),
                     ("$id", extensionId)))
        {
            result[key] = value;
        }

        return result;
    }

    public void Set(string extensionId, string key, string json)
        => database.Execute(
            """
            INSERT INTO extension_data(extension, key, value) VALUES($id, $key, $value)
            ON CONFLICT(extension, key) DO UPDATE SET value = excluded.value
            """,
            ("$id", extensionId),
            ("$key", key),
            ("$value", json));

    public void Remove(string extensionId, string key)
        => database.Execute("DELETE FROM extension_data WHERE extension = $id AND key = $key", ("$id", extensionId), ("$key", key));

    public void Clear(string extensionId)
        => database.Execute("DELETE FROM extension_data WHERE extension = $id", ("$id", extensionId));
}
