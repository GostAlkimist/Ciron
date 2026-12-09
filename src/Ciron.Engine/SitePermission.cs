namespace Ciron.Engine;

/// <summary>Device capabilities a site can ask for (RF-ESC-14). All are denied unless the user grants them per site.</summary>
public enum SitePermission
{
    Location,
    Camera,
    Microphone,
}

/// <summary>
/// A page asks for one or more capabilities. <see cref="Grant"/> starts false: with no handler,
/// or a handler that does nothing, the request is denied without any dialog (RF-ESC-14).
/// </summary>
public sealed class PermissionRequestedEventArgs(Uri? origin, IReadOnlyList<SitePermission> permissions) : EventArgs
{
    /// <summary>Origin of the requesting page; null when the engine could not tell (always denied).</summary>
    public Uri? Origin { get; } = origin;

    public IReadOnlyList<SitePermission> Permissions { get; } = permissions;

    public bool Grant { get; set; }
}
