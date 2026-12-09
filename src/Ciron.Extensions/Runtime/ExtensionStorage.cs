using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ciron.Extensions.Runtime;

/// <summary>Where each extension's storage.local lives. The real one is the encrypted database.</summary>
public interface IExtensionDataStore
{
    IReadOnlyDictionary<string, string> Load(string extensionId);

    void Set(string extensionId, string key, string json);

    void Remove(string extensionId, string key);

    void Clear(string extensionId);
}

public sealed class InMemoryExtensionDataStore : IExtensionDataStore
{
    private readonly Dictionary<string, Dictionary<string, string>> _data = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public IReadOnlyDictionary<string, string> Load(string extensionId)
    {
        lock (_gate)
        {
            return _data.TryGetValue(extensionId, out var items) ? new Dictionary<string, string>(items, StringComparer.Ordinal) : [];
        }
    }

    public void Set(string extensionId, string key, string json)
    {
        lock (_gate)
        {
            if (!_data.TryGetValue(extensionId, out var items))
            {
                _data[extensionId] = items = new Dictionary<string, string>(StringComparer.Ordinal);
            }

            items[key] = json;
        }
    }

    public void Remove(string extensionId, string key)
    {
        lock (_gate)
        {
            if (_data.TryGetValue(extensionId, out var items))
            {
                items.Remove(key);
            }
        }
    }

    public void Clear(string extensionId)
    {
        lock (_gate)
        {
            _data.Remove(extensionId);
        }
    }
}

/// <summary>
/// storage.local for one extension (RF-EXT-07): JSON values by key, with a size limit. Each
/// extension only ever sees its own area.
/// </summary>
public sealed class ExtensionStorageArea(IExtensionDataStore store, string extensionId)
{
    /// <summary>Total bytes (keys plus JSON values) one extension may keep.</summary>
    public const int QuotaBytes = 5 * 1024 * 1024;

    public const int MaxKeyLength = 256;

    private readonly Lock _gate = new();

    /// <summary>Everything stored, as one JSON object.</summary>
    public JsonObject GetAll()
    {
        var result = new JsonObject();
        foreach (var (key, json) in store.Load(extensionId))
        {
            try
            {
                result[key] = JsonNode.Parse(json);
            }
            catch (JsonException)
            {
                // A damaged value is dropped rather than breaking the extension.
            }
        }

        return result;
    }

    /// <summary>Stores the members of a JSON object. Returns an error text, or null when stored.</summary>
    public string? Set(JsonNode? items)
    {
        if (items is not JsonObject values)
        {
            return "storage.local.set expects an object";
        }

        lock (_gate)
        {
            var current = store.Load(extensionId).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var pending = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in values)
            {
                if (key.Length is 0 or > MaxKeyLength)
                {
                    return "storage.local: invalid key";
                }

                pending[key] = value?.ToJsonString() ?? "null";
            }

            foreach (var (key, json) in pending)
            {
                current[key] = json;
            }

            long size = 0;
            foreach (var (key, json) in current)
            {
                size += Encoding.UTF8.GetByteCount(key) + Encoding.UTF8.GetByteCount(json);
            }

            if (size > QuotaBytes)
            {
                return "storage.local: quota exceeded";
            }

            foreach (var (key, json) in pending)
            {
                store.Set(extensionId, key, json);
            }

            return null;
        }
    }

    public void Remove(JsonNode? keys)
    {
        IEnumerable<string?> names = keys switch
        {
            JsonArray array => array.Select(k => k is JsonValue v && v.TryGetValue<string>(out var s) ? s : null),
            JsonValue single when single.TryGetValue<string>(out var s) => [s],
            _ => [],
        };
        lock (_gate)
        {
            foreach (var name in names)
            {
                if (name is not null)
                {
                    store.Remove(extensionId, name);
                }
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            store.Clear(extensionId);
        }
    }
}
