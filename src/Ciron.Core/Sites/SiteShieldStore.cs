namespace Ciron.Core.Sites;

/// <summary>
/// Per-site Shield choice (RF-ESC-19, entity AjustesSitio.nivelEscudo). On Android the network
/// level is global (RES-05, CA-01), so the per-site choice only relaxes the layers that can be
/// per site: tracker blocking. The network route, the uniform profile and third-party cookie
/// blocking never change per site, and nothing is ever relaxed automatically. In memory here;
/// P1.10 persists it encrypted. Thread-safe.
/// </summary>
public sealed class SiteShieldStore
{
    private readonly object _gate = new();
    private readonly HashSet<string> _relaxed = new(StringComparer.Ordinal);

    public event EventHandler? Changed;

    /// <summary>True when the user chose reduced protection for the site of this host.</summary>
    public bool IsRelaxed(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        lock (_gate)
        {
            return _relaxed.Contains(host.ToLowerInvariant());
        }
    }

    public bool SetRelaxed(Uri? site, bool relaxed)
    {
        if (site is not { IsAbsoluteUri: true } || site.Scheme != Uri.UriSchemeHttps || site.IdnHost.Length == 0)
        {
            return false;
        }

        var host = site.IdnHost.ToLowerInvariant();
        lock (_gate)
        {
            if (!(relaxed ? _relaxed.Add(host) : _relaxed.Remove(host)))
            {
                return true;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_gate)
        {
            return [.. _relaxed.Order(StringComparer.Ordinal)];
        }
    }

    public void Load(IEnumerable<string> hosts)
    {
        lock (_gate)
        {
            _relaxed.Clear();
            foreach (var host in hosts)
            {
                if (Uri.CheckHostName(host) != UriHostNameType.Unknown)
                {
                    _relaxed.Add(host.ToLowerInvariant());
                }
            }
        }
    }

    /// <summary>Forgets every site ("Borrar todo", RF-FAV-03).</summary>
    public void Clear()
    {
        Load([]);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
