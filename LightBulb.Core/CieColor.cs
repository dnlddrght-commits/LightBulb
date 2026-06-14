using System;

namespace LightBulb.Core;

// Conversions from CIE 1931 chromaticity to displayable RGB. Shared by the gamma
// pipeline (screen tint) and the dashboard (color swatches for the light bars).
public static class CieColor
{
    // Converts a CIE 1931 xy chromaticity into linear-then-gamma-encoded RGB,
    // normalized so the brightest channel is 1 (overall level is applied separately).
    public static (double Red, double Green, double Blue) XyToRgb(double x, double y)
    {
        // xy -> XYZ at unit luminance.
        if (y <= 0)
            return (1, 1, 1);

        var bigX = x / y;
        const double bigY = 1.0;
        var bigZ = (1 - x - y) / y;

        // XYZ -> linear sRGB (D65).
        var r = bigX * 3.2406 - bigY * 1.5372 - bigZ * 0.4986;
        var g = -bigX * 0.9689 + bigY * 1.8758 + bigZ * 0.0415;
        var b = bigX * 0.0557 - bigY * 0.2040 + bigZ * 1.0570;

        // Clip out-of-gamut negatives, then sRGB gamma-encode.
        r = GammaEncode(Math.Max(r, 0));
        g = GammaEncode(Math.Max(g, 0));
        b = GammaEncode(Math.Max(b, 0));

        // Normalize so the strongest channel is fully on; brightness handles the level.
        var max = Math.Max(r, Math.Max(g, b));
        if (max <= 0)
            return (1, 1, 1);

        return (r / max, g / max, b / max);
    }

    private static double GammaEncode(double channel) =>
        channel <= 0.0031308 ? 12.92 * channel : 1.055 * Math.Pow(channel, 1 / 2.4) - 0.055;
}
