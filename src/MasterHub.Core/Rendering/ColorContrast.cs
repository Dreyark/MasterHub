using System;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>How well a text colour stands out from its background (the WCAG contrast ratio, 1 to 21).</summary>
public static class ColorContrast
{
    /// <summary>Below this even the large bold text of a key is hard to read.</summary>
    public const double ReadableOnAKey = 3.0;

    public static double Ratio(SKColor a, SKColor b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(SKColor c) => 0.2126 * Linear(c.Red) + 0.7152 * Linear(c.Green) + 0.0722 * Linear(c.Blue);

    private static double Linear(byte channel)
    {
        double v = channel / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
