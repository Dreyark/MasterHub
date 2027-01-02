using System;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>The one colour that stands for a cover: its most common strong colour, made bright enough for the deck.</summary>
public static class CoverColor
{
    private const int Side = 48;
    private const int Hues = 24;

    /// <summary>Below this share of coloured pixels the cover counts as grey.</summary>
    private const double LeastColored = 0.02;

    /// <returns><c>null</c> for a grey cover or something that is not a picture.</returns>
    public static SKColor? Of(byte[]? picture)
    {
        if (picture is not { Length: > 0 }) return null;
        try
        {
            using var full = SKBitmap.Decode(picture);
            if (full == null || full.Width == 0 || full.Height == 0) return null;
            using var small = full.Resize(new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return small == null ? null : Of(small.Pixels);
        }
        catch (Exception) { return null; }   // a broken picture is no cover
    }

    private static SKColor? Of(SKColor[] pixels)
    {
        var weight = new double[Hues];
        var sum = new (double R, double G, double B)[Hues];
        int colored = 0;
        foreach (var p in pixels)
        {
            p.ToHsv(out float h, out float s, out float v);
            if (p.Alpha < 128 || s < 25f || v < 20f) continue;
            colored++;
            int bin = (int)(h / 360f * Hues) % Hues;
            double w = s * v;   // a small strong area counts more than a large dull one
            weight[bin] += w;
            sum[bin] = (sum[bin].R + p.Red * w, sum[bin].G + p.Green * w, sum[bin].B + p.Blue * w);
        }

        if (colored < pixels.Length * LeastColored) return null;

        // a colour on the border of two bins must not lose against a weaker one in the middle of its bin
        int best = 0;
        double most = -1;
        for (int i = 0; i < Hues; i++)
        {
            double around = weight[i] + 0.5 * (weight[(i + 1) % Hues] + weight[(i + Hues - 1) % Hues]);
            if (weight[i] > 0 && around > most) (best, most) = (i, around);
        }

        var (r, g, b) = sum[best];
        double total = weight[best];
        new SKColor((byte)(r / total), (byte)(g / total), (byte)(b / total)).ToHsv(out float hue, out float saturation, out float value);
        return SKColor.FromHsv(hue, Math.Clamp(saturation, 45f, 90f), Math.Max(value, 85f));
    }
}
