using System.Text.Json;
using System.Text.Json.Serialization;
using Ciron.Engine;
using Ciron.Shield.Network;

namespace Ciron.Core.Storage;

/// <summary>
/// Keeps per-site permissions, per-site Shield settings and the network settings in the encrypted
/// database, and restores them at start-up (RF-ESC-14, RF-ESC-19, CU-07; CLAUDE.md rule 7).
/// Level Reducido is never restored: after a restart Ciron is back at Máximo, so a direct
/// connection always needs a fresh, explicit choice.
/// </summary>
public sealed class SessionPersistence
{
    private const string PermissionsKey = "site.permissions";
    private const string SiteShieldKey = "site.shield";
    private const string NetworkKey = "network";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly KeyValueStore _store;
    private readonly BrowserSession _session;
    private bool _restoring;

    public SessionPersistence(KeyValueStore store, BrowserSession session)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(session);
        _store = store;
        _session = session;
        session.Permissions.Changed += (_, _) => Save(PermissionsKey, session.Permissions.Snapshot());
        session.SiteShield.Changed += (_, _) => Save(SiteShieldKey, session.SiteShield.Snapshot());
        session.NetworkChanged += (_, _) => SaveNetwork();
    }

    /// <summary>Loads what the previous run kept. Call before the Shield starts.</summary>
    public void Restore()
    {
        _restoring = true;
        try
        {
            if (Read<Dictionary<string, List<SitePermission>>>(PermissionsKey) is { } permissions)
            {
                _session.Permissions.Load(permissions.Select(p =>
                    new KeyValuePair<string, IReadOnlyList<SitePermission>>(p.Key, p.Value)));
            }

            if (Read<List<string>>(SiteShieldKey) is { } relaxed)
            {
                _session.SiteShield.Load(relaxed);
            }

            if (Read<ShieldNetworkSettings>(NetworkKey) is { Level: ShieldLevel.Standard, IsValid: true } network)
            {
                _session.RestoreNetwork(network);
            }
        }
        finally
        {
            _restoring = false;
        }
    }

    private void SaveNetwork()
    {
        if (_session.NetworkSettings is { Level: ShieldLevel.Standard } settings)
        {
            Save(NetworkKey, settings);
        }
        else
        {
            _store.Delete(NetworkKey);
        }
    }

    private void Save<T>(string key, T value)
    {
        if (!_restoring)
        {
            _store.Set(key, JsonSerializer.Serialize(value, Json));
        }
    }

    private T? Read<T>(string key)
        where T : class
    {
        try
        {
            return _store.Get(key) is { } document ? JsonSerializer.Deserialize<T>(document, Json) : null;
        }
        catch (JsonException)
        {
            return null; // A damaged document is ignored: defaults apply.
        }
    }
}
