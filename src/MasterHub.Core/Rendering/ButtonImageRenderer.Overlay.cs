using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>Pictures of the dial layers (T-19): a message or a value on the round dial, and the answer keys of a question.</summary>
public static partial class ButtonImageRenderer
{
    /// <summary>The dial is round: text stays inside the middle 170 px of the 240 px picture.</summary>
    public const int DialSafeSize = 170;

    private static readonly SKColor DefaultOverlayColor = new(0x7C, 0x4D, 0xFF);

    /// <summary>The part of a ring on the dial that is not lit.</summary>
    private static readonly SKColor DialTrackColor = new(0x2A, 0x2D, 0x3A);

    /// <summary>
    /// The colour of a ring or a caption on the black dial. A new profile gives the dial black (the deck stays dark), and that would hide them,
    /// so a colour that cannot be told from the unlit part gives way to the standard one.
    /// </summary>
    private static SKColor AccentOnBlack(string? colorHex) =>
        SKColor.TryParse(colorHex, out var c) && Math.Max(c.Red, Math.Max(c.Green, c.Blue)) >= 0x60 ? c : DefaultOverlayColor;

    public static byte[] RenderDialOverlay(string title, string text, string? colorHex, int? percent = null)
    {
        using var surface = SKSurface.Create(new SKImageInfo(DialWidth, DialHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        var accent = AccentOnBlack(colorHex);
        DrawDialRing(canvas, accent, percent);

        float centre = DialWidth / 2f;
        bool hasTitle = !string.IsNullOrWhiteSpace(title);
        if (hasTitle) DrawFitted(canvas, title, accent, new SKRect(centre - 60, 45, centre + 60, 75), 20, 13, maxLines: 1);

        // a value is one big number; a message may wrap over several lines
        var body = hasTitle ? new SKRect(centre - 72, 80, centre + 72, 180) : new SKRect(centre - 72, 60, centre + 72, 180);
        DrawFitted(canvas, text, SKColors.White, body, percent == null ? 30 : 52, 15, maxLines: percent == null ? 4 : 1);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    /// <summary>One answer of a question: a key filled with the question's colour.</summary>
    public static byte[] RenderAnswerKey(string answer, string? colorHex)
    {
        using var surface = SKSurface.Create(new SKImageInfo(ButtonWidth, ButtonHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        var fill = SKColor.TryParse(colorHex, out var parsed) ? parsed : DefaultOverlayColor;
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(3, 3, ButtonWidth - 3, ButtonHeight - 3), 9, 9, paint);

        bool light = fill.Red * 0.299 + fill.Green * 0.587 + fill.Blue * 0.114 > 140;
        DrawFitted(canvas, answer, light ? SKColors.Black : SKColors.White, new SKRect(7, 7, ButtonWidth - 7, ButtonHeight - 7), 19, 10, maxLines: 3);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    private static void DrawDialRing(SKCanvas canvas, SKColor accent, int? percent)
    {
        var bounds = new SKRect(8, 8, DialWidth - 8, DialHeight - 8);
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 8, StrokeCap = SKStrokeCap.Round, IsAntialias = true };

        if (percent is not { } value)
        {
            paint.Color = accent;
            canvas.DrawOval(bounds, paint);
            return;
        }

        const float start = 135, sweep = 270;   // a gauge that is open at the bottom
        paint.Color = DialTrackColor;
        canvas.DrawArc(bounds, start, sweep, false, paint);

        if (value <= 0) return;
        paint.Color = accent;
        canvas.DrawArc(bounds, start, sweep * Math.Min(value, 100) / 100f, false, paint);
    }

    /// <summary>The largest size (between the two) at which the text fits the box; what still does not fit is cut with an ellipsis.</summary>
    private static void DrawFitted(SKCanvas canvas, string text, SKColor color, SKRect box, float maxSize, float minSize, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var typeface = ResolveTypeface(text, null);
        // a word is made smaller rather than cut in two; text without spaces (Japanese, Chinese) may break anywhere
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w.All(c => c < '\u2E80')).ToList();
        float size = maxSize;
        List<string> lines;
        while (true)
        {
            using var probe = new SKFont(typeface, size);
            lines = WrapTextLines(text, probe, box.Width);
            bool fits = lines.Count <= maxLines && lines.Count * size * 1.2f <= box.Height && words.All(w => probe.MeasureText(w) <= box.Width);
            if (fits || size <= minSize) break;
            size = Math.Max(minSize, size - 2);
        }

        using var font = new SKFont(typeface, size) { Edging = SKFontEdging.Antialias, Subpixel = true };
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        int room = Math.Max(1, Math.Min(maxLines, (int)(box.Height / (size * 1.2f))));
        if (lines.Count > room)
        {
            lines = lines.Take(room).ToList();
            string last = lines[^1];
            while (last.Length > 0 && font.MeasureText(last + "…") > box.Width) last = last[..^1];
            lines[^1] = last + "…";
        }

        float lineHeight = size * 1.2f;
        float y = box.MidY - lines.Count * lineHeight / 2f + size * 0.95f;
        foreach (string line in lines)
        {
            font.Typeface = ResolveTypeface(line, null);   // line by line: a font that has Japanese may lack Polish
            DrawLine(canvas, line, box.MidX, y, SKTextAlign.Center, font, GetOrCreateTypeface("Segoe UI", SKFontStyle.Bold), paint);
            y += lineHeight;
        }
    }
}
