namespace Ciron.Shield;

/// <summary>
/// States of the Escudo Espejo (skill ciron-escudo): Inactive -> Connecting -> Active; any error -> Blocked.
/// Only <see cref="Active"/> lets the browser navigate (RF-ESC-01, RF-ESC-03, RNF-FIA-03).
/// </summary>
public enum ShieldStatus
{
    Inactive,
    Connecting,
    Active,
    Blocked,
}
