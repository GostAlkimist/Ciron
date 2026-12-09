using ZXing;
using ZXing.Common;

namespace Ciron.Shield.Qr;

/// <summary>
/// Decodes a QR code from camera pixels on the device, with ZXing.Net (Apache-2.0, managed code,
/// no network). The image never leaves the app (RF-QR-01, RF-QR-04).
/// </summary>
public static class QrDecoder
{
    /// <summary>
    /// Text of the QR code in packed ARGB pixels (one int per pixel, as Android bitmaps give them),
    /// or null when none is found.
    /// </summary>
    public static string? DecodeArgbPixels(int[] pixels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0 || pixels.Length < width * height)
        {
            return null;
        }

        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var p = pixels[i];
            var o = i * 4;
            rgba[o] = (byte)(p >> 16);
            rgba[o + 1] = (byte)(p >> 8);
            rgba[o + 2] = (byte)p;
            rgba[o + 3] = 255;
        }

        return DecodeRgba(rgba, width, height);
    }

    /// <summary>Text of the QR code in an RGBA image (4 bytes per pixel), or null when none is found.</summary>
    public static string? DecodeRgba(byte[] rgba, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4)
        {
            return null;
        }

        // Several passes: a camera frame first, then light-on-dark codes, then a clean, axis-aligned
        // image (a screenshot), which the detector for photos sometimes misses.
        foreach (var (inverted, pure) in new[] { (false, false), (true, false), (false, true) })
        {
            var reader = new BarcodeReaderGeneric
            {
                Options = new DecodingOptions
                {
                    PossibleFormats = [BarcodeFormat.QR_CODE],
                    TryHarder = true,
                    TryInverted = inverted,
                    PureBarcode = pure,
                },
            };
            var text = reader.Decode(rgba, width, height, RGBLuminanceSource.BitmapFormat.RGBA32)?.Text;
            if (text is not null)
            {
                return text;
            }
        }

        return null;
    }
}
