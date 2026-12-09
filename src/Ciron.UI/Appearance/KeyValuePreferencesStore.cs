using Ciron.Core.Storage;
using Ciron.Personalization;

namespace Ciron.UI.Appearance;

/// <summary>Keeps the preferences document in the encrypted database (CLAUDE.md rule 7).</summary>
public sealed class KeyValuePreferencesStore(KeyValueStore store) : IPreferencesStore
{
    private const string Key = "preferences";

    public string? Load() => store.Get(Key);

    public void Save(string document) => store.Set(Key, document);

    public void Delete() => store.Delete(Key);
}
