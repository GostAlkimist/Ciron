using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ciron.Personalization;

/// <summary>Where preferences are kept. The real store is encrypted (CLAUDE.md rule 7, RNF-SEG-01).</summary>
public interface IPreferencesStore
{
    /// <summary>The stored document, or null when nothing was saved yet.</summary>
    string? Load();

    void Save(string document);

    void Delete();
}

/// <summary>Keeps preferences only while Ciron runs. Used in tests and where no encrypted store exists.</summary>
public sealed class InMemoryPreferencesStore : IPreferencesStore
{
    private string? _document;

    public string? Load() => _document;

    public void Save(string document) => _document = document;

    public void Delete() => _document = null;
}

/// <summary>
/// Current preferences, their validation and persistence. Changes apply at once: listeners get
/// <see cref="Changed"/> and no restart is needed (RF-PER-01).
/// </summary>
public sealed class PreferencesService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    private readonly IPreferencesStore _store;
    private readonly Lock _gate = new();
    private UserPreferences _current;

    public PreferencesService(IPreferencesStore? store = null)
    {
        _store = store ?? new InMemoryPreferencesStore();
        _current = Deserialize(SafeLoad());
    }

    public event EventHandler? Changed;

    public UserPreferences Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>Applies a change, saves it and notifies. Invalid values are normalized, never stored as given.</summary>
    public UserPreferences Update(Func<UserPreferences, UserPreferences> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        UserPreferences updated;
        lock (_gate)
        {
            updated = PreferencesValidator.Normalize(change(_current));
            if (Serialize(updated) == Serialize(_current))
            {
                return _current;
            }

            _current = updated;
            _store.Save(Serialize(updated));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    /// <summary>Back to a fresh install (RF-FAV-03).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _current = UserPreferences.Default;
            _store.Delete();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public PreferenceError AddSearchEngine(string? name, string? template, bool makeDefault)
    {
        var error = PreferencesValidator.CheckSearchEngine(name, template);
        if (error != PreferenceError.None)
        {
            return error;
        }

        var entry = new SearchEngineEntry(name!.Trim(), template!.Trim());
        if (Current.SearchEngines.Exists(e => string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return PreferenceError.NameTaken;
        }

        Update(p => p with
        {
            SearchEngines = p.SearchEngines.Add(entry),
            DefaultSearchEngine = makeDefault ? entry.Name : p.DefaultSearchEngine,
        });
        return PreferenceError.None;
    }

    public PreferenceError RemoveSearchEngine(string name)
    {
        if (Current.SearchEngines.Count <= 1)
        {
            return PreferenceError.LastSearchEngine;
        }

        Update(p => p with { SearchEngines = p.SearchEngines.RemoveAll(e => e.Name == name) });
        return PreferenceError.None;
    }

    public PreferenceError SetHomeUrl(string? address)
    {
        var error = PreferencesValidator.CheckAddress(address);
        if (error == PreferenceError.None)
        {
            Update(p => p with { HomePage = HomePageKind.Url, HomeUrl = address!.Trim() });
        }

        return error;
    }

    public PreferenceError AddQuickLink(string? title, string? address)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return PreferenceError.NameRequired;
        }

        var error = PreferencesValidator.CheckAddress(address);
        if (error == PreferenceError.None)
        {
            Update(p => p with { QuickLinks = p.QuickLinks.Add(new QuickLink(title.Trim(), address!.Trim())) });
        }

        return error;
    }

    public static string Serialize(UserPreferences preferences) => JsonSerializer.Serialize(preferences, Json);

    /// <summary>The current settings as a document, for an encrypted export (RF-PER-08).</summary>
    public string Export() => Serialize(Current);

    /// <summary>
    /// Replaces the settings with those in <paramref name="document"/> (from a decrypted export),
    /// normalizing them, and saves. Returns false when the document is not valid settings.
    /// </summary>
    public bool Import(string? document)
    {
        if (string.IsNullOrWhiteSpace(document))
        {
            return false;
        }

        UserPreferences imported;
        try
        {
            imported = PreferencesValidator.Normalize(JsonSerializer.Deserialize<UserPreferences>(document, Json));
        }
        catch (JsonException)
        {
            return false;
        }

        lock (_gate)
        {
            _current = imported;
            _store.Save(Serialize(imported));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Reads a stored document; anything unreadable gives the defaults instead of an error.</summary>
    public static UserPreferences Deserialize(string? document)
    {
        if (string.IsNullOrWhiteSpace(document))
        {
            return UserPreferences.Default;
        }

        try
        {
            return PreferencesValidator.Normalize(JsonSerializer.Deserialize<UserPreferences>(document, Json));
        }
        catch (JsonException)
        {
            return UserPreferences.Default;
        }
    }

    private string? SafeLoad()
    {
        try
        {
            return _store.Load();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
