namespace Ciron.Shield.Signing;

/// <summary>
/// Claves públicas y direcciones del proyecto para todo lo que se verifica con firma Ed25519
/// (CLAUDE.md regla 8, RNF-SEG-02): listas de rastreadores, catálogo de extensiones y
/// manifiesto de actualización.
///
/// Aquí solo vive la clave PÚBLICA. La clave privada se guarda fuera del repositorio (secreto de
/// GitHub) y se usa con la herramienta <c>tools/Ciron.Sign</c>. Para rotar la clave, genera un par
/// nuevo con <c>ciron-sign keygen</c>, pega aquí la pública y vuelve a firmar los archivos.
///
/// Los archivos firmados se publican como <b>assets de la última release</b> del repositorio; cada
/// archivo va acompañado de su firma en <c>&lt;archivo&gt;.sig</c> (base64). Todas las descargas
/// pasan por el túnel del Escudo (regla 3).
/// </summary>
public static class CironTrust
{
    /// <summary>Identificador de la clave de firma del proyecto (debe coincidir con el de los paquetes).</summary>
    public const string ProjectKeyId = "arcasoft-ciron-1";

    /// <summary>
    /// Clave pública Ed25519 del proyecto en base64 (32 bytes). Cadena vacía = sin configurar
    /// (todo lo firmado queda deshabilitado y se usa solo lo que trae la app).
    /// </summary>
    public const string ProjectPublicKeyBase64 = "xgUuUD6zw94NfceCUOCbkndaH7g2DRAQEwYFWYsZibM=";

    private const string ReleaseBase = "https://github.com/GostAlkimist/Ciron/releases/latest/download/";

    /// <summary>Lista de rastreadores firmada (RF-ESC-15, RF-ESC-17).</summary>
    public static Uri TrackerListUri { get; } = new(ReleaseBase + "trackers.txt");

    /// <summary>Índice del catálogo de extensiones firmado (RF-EXT-01, RI-COM-03).</summary>
    public static Uri ExtensionCatalogUri { get; } = new(ReleaseBase + "catalogo.json");

    /// <summary>Manifiesto de actualización firmado (RF-ACT-01).</summary>
    public static Uri UpdateManifestUri { get; } = new(ReleaseBase + "actualizacion.json");

    /// <summary>La clave pública del proyecto en bytes, o null si todavía no está configurada.</summary>
    public static byte[]? ProjectPublicKey { get; } =
        Ed25519Verifier.ParseBase64(ProjectPublicKeyBase64, Ed25519Verifier.PublicKeyLength);

    /// <summary>True cuando hay una clave pública válida: solo entonces se activa lo firmado.</summary>
    public static bool IsConfigured => ProjectPublicKey is not null;
}
