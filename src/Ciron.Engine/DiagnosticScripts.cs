namespace Ciron.Engine;

/// <summary>
/// Scripts used by the Fase 0 prototypes to prove that document-start injection works (P0.2).
/// The probe only writes a fixed marker; it never reads or reports page data.
/// </summary>
public static class DiagnosticScripts
{
    /// <summary>Marker written to the console by <see cref="DocumentStartProbe"/>.</summary>
    public const string ProbeMarker = "ciron-ok";

    /// <summary>Runs once per top-level document, at document start.</summary>
    public const string DocumentStartProbe =
        "if (window === window.top) { console.log('" + ProbeMarker + "'); }";
}
