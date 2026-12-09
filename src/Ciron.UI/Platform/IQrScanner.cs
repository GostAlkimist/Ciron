namespace Ciron.UI.Platform;

/// <summary>
/// Scans a QR code with the camera (RF-QR-01). The platform asks for the camera permission only
/// when the scanner opens. Returns the raw content, or null when the user cancels or denies.
/// </summary>
public interface IQrScanner
{
    Task<string?> ScanAsync();
}
