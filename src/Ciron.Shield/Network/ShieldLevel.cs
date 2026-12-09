namespace Ciron.Shield.Network;

/// <summary>
/// Network levels of the Shield (SRS glossary). The other layers (uniform profile, headers,
/// containers, tracker blocking) stay on in every level.
/// </summary>
public enum ShieldLevel
{
    /// <summary>All traffic through Tor (Arti). RF-ESC-02.</summary>
    Maximum,

    /// <summary>All traffic through the user's own SOCKS5 or HTTP proxy. RF-ESC-04.</summary>
    Standard,

    /// <summary>Direct connection, names resolved by DNS over HTTPS. Only by explicit user choice.</summary>
    Reduced,
}

public enum ProxyKind
{
    Socks5,
    Http,
}

/// <summary>The user's own proxy (CU-07). The password is never logged nor shown back.</summary>
public sealed record ProxySettings(ProxyKind Kind, string Host, int Port, string? UserName = null, string? Password = null)
{
    public bool HasCredentials => !string.IsNullOrEmpty(UserName);

    /// <summary>True when host and port can be used. No network access.</summary>
    public bool IsValid
        => Port is > 0 and <= 65535
           && !string.IsNullOrWhiteSpace(Host)
           && Uri.CheckHostName(Host.Trim()) != UriHostNameType.Unknown
           && (UserName?.Length ?? 0) <= 255
           && (Password?.Length ?? 0) <= 255;

    // Records print every property: keep the password out of logs and debuggers.
    public override string ToString() => $"{Kind} {Host}:{Port}";
}

/// <summary>What the user chose for the network layer. The default is always Maximum.</summary>
public sealed record ShieldNetworkSettings(ShieldLevel Level = ShieldLevel.Maximum, ProxySettings? Proxy = null)
{
    public static ShieldNetworkSettings Default { get; } = new();

    /// <summary>Standard needs a valid proxy; the other levels need nothing.</summary>
    public bool IsValid => Level != ShieldLevel.Standard || Proxy is { IsValid: true };
}
