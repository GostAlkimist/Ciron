namespace Ciron.Engine;

/// <summary>One brand of the Sec-CH-UA list.</summary>
public sealed record ClientHintBrand(string Brand, string MajorVersion, string FullVersion);

/// <summary>
/// Uniform User-Agent Client Hints (RF-ESC-11): what the engine answers in Sec-CH-UA-* headers.
/// Values come from the published uniform profile, never from the device.
/// </summary>
public sealed record ClientHints(
    IReadOnlyList<ClientHintBrand> Brands,
    string FullVersion,
    string Platform,
    string PlatformVersion,
    string Model,
    bool Mobile,
    string Architecture,
    string Bitness);
