using Ciron.Engine;

namespace Ciron.Core.Sites;

/// <summary>
/// Per-site permissions for camera, microphone and location (RF-ESC-14, entity AjustesSitio).
/// Nothing is granted by default and only an explicit user action grants. Keyed by host of an
/// https origin. Kept in memory here; P1.10 persists it in the encrypted store. Thread-safe.
/// </summary>
public sealed class SitePermissionStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<SitePermission>> _granted = new(StringComparer.Ordinal);

    /// <summary>Raised after any change, for the storage layer and the site panel.</summary>
    public event EventHandler? Changed;

    public bool IsGranted(Uri? origin, SitePermission permission)
    {
        if (KeyOf(origin) is not { } key)
        {
            return false;
        }

        lock (_gate)
        {
            return _granted.TryGetValue(key, out var set) && set.Contains(permission);
        }
    }

    /// <summary>True only when the origin is https and every requested permission was granted to its host.</summary>
    public bool AreAllGranted(Uri? origin, IReadOnlyList<SitePermission> permissions)
        => permissions.Count > 0 && permissions.All(p => IsGranted(origin, p));

    /// <summary>Grants or revokes one permission for a site. Returns false for origins that cannot hold permissions.</summary>
    public bool Set(Uri? origin, SitePermission permission, bool granted)
    {
        if (KeyOf(origin) is not { } key)
        {
            return false;
        }

        lock (_gate)
        {
            if (granted)
            {
                if (!_granted.TryGetValue(key, out var set))
                {
                    _granted[key] = set = [];
                }

                set.Add(permission);
            }
            else if (_granted.TryGetValue(key, out var set))
            {
                set.Remove(permission);
                if (set.Count == 0)
                {
                    _granted.Remove(key);
                }
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Every site with at least one permission, for persistence and for the settings list.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<SitePermission>> Snapshot()
    {
        lock (_gate)
        {
            return _granted.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<SitePermission>)pair.Value.Order().ToArray(),
                StringComparer.Ordinal);
        }
    }

    /// <summary>Replaces the content with what the encrypted store holds (start-up).</summary>
    public void Load(IEnumerable<KeyValuePair<string, IReadOnlyList<SitePermission>>> entries)
    {
        lock (_gate)
        {
            _granted.Clear();
            foreach (var (host, permissions) in entries)
            {
                if (permissions.Count > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown)
                {
                    _granted[host.ToLowerInvariant()] = [.. permissions];
                }
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _granted.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Only secure origins can hold permissions; the key is the host, lower case, in punycode.
    private static string? KeyOf(Uri? origin)
        => origin is { IsAbsoluteUri: true } && origin.Scheme == Uri.UriSchemeHttps && origin.IdnHost.Length > 0
            ? origin.IdnHost.ToLowerInvariant()
            : null;
}
