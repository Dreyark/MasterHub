using System;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>Clock faces of the timers (T-13): a small one on the key, a large one on the round dial.</summary>
public static partial class ButtonImageRenderer
{
    /// <summary>
    /// Draws a clock face over a rendered key picture whose time stands at the bottom: a slice that starts at twelve o'clock and shrinks
    /// with the time left, a hand at its end and twelve marks. A PNG stays a transparent PNG, anything else becomes a JPEG.
    /// </summary>
    /// <param name="besideRing">The key also has the ring of <see cref="WithTimerRing"/>: the face keeps clear of it.</param>
    public static byte[] WithTimerClock(byte[] keyPicture, double fraction, string? colorHex, bool besideRing = false)
    {
        if (keyPicture == null || keyPicture.Length == 0) return keyPicture ?? Array.Empty<byte>();
        using var bitmap = TryDecode(keyPicture);
        if (bitmap == null) return keyPicture;

        int w = bitmap.Width, h = bitmap.Height;
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(bitmap, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Nearest), null);

        var color = SKColor.TryParse(colorHex, out var own) ? own : SKColors.White;
        float px = w / 72f;
        float radius = (besideRing ? 21f : 24f) * px;
        var centre = new SKPoint(w / 2f, (besideRing ? 29.5f : 29f) * px);
        float part = (float)Math.Clamp(fraction, 0, 1);

        DrawClockSlice(canvas, centre, radius - 5f * px, part, color.WithAlpha(0x70));
        DrawClockMarks(canvas, centre, radius, 12, 3f * px, 1.4f * px, _ => color.WithAlpha(0xC8));

        using (var ink = new SKPaint { IsAntialias = true, Color = color, StrokeWidth = 2.2f * px, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke })
            canvas.DrawLine(centre, OnClock(centre, radius - 6f * px, part), ink);
        using (var hub = new SKPaint { IsAntialias = true, Color = color }) canvas.DrawCircle(centre, 2.4f * px, hub);

        using var image = surface.Snapshot();
        bool png = keyPicture.Length > 4 && keyPicture[0] == 0x89 && keyPicture[1] == 0x50;
        using var data = png ? image.Encode(SKEncodedImageFormat.Png, 100) : JpegEncoding.Encode(image, 100);
        return data.ToArray();
    }

    /// <summary>The time left on the round dial: sixty marks, lit for the part that is left, around the digits.</summary>
    public static byte[] RenderDialTimer(string text, string? title, double fraction, string? colorHex)
    {
        using var surface = SKSurface.Create(new SKImageInfo(DialWidth, DialHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        var accent = AccentOnBlack(colorHex);
        var centre = new SKPoint(DialWidth / 2f, DialHeight / 2f);
        float radius = DialWidth / 2f - 8f, part = (float)Math.Clamp(fraction, 0, 1);

        DrawClockSlice(canvas, centre, radius - 20f, part, accent.WithAlpha(0x30));
        int lit = (int)Math.Ceiling(part * 60 - 0.0001);
        DrawClockMarks(canvas, centre, radius, 60, 14f, 4f, i => i < lit ? accent : DialTrackColor);

        if (!string.IsNullOrWhiteSpace(title)) DrawFitted(canvas, title, accent, new SKRect(centre.X - 60, 56, centre.X + 60, 86), 20, 13, maxLines: 1);
        DrawFitted(canvas, text, SKColors.White, new SKRect(centre.X - 80, 85, centre.X + 80, 155), 52, 24, maxLines: 1);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    /// <summary>The point at <paramref name="turn"/> (0 = twelve o'clock, clockwise to 1).</summary>
    private static SKPoint OnClock(SKPoint centre, float radius, float turn)
    {
        float angle = turn * 2f * MathF.PI;
        return new SKPoint(centre.X + radius * MathF.Sin(angle), centre.Y - radius * MathF.Cos(angle));
    }

    private static void DrawClockSlice(SKCanvas canvas, SKPoint centre, float radius, float part, SKColor color)
    {
        if (part <= 0) return;
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        if (part >= 1) canvas.DrawCircle(centre, radius, paint);
        else canvas.DrawArc(new SKRect(centre.X - radius, centre.Y - radius, centre.X + radius, centre.Y + radius), -90, 360 * part, true, paint);
    }

    private static void DrawClockMarks(SKCanvas canvas, SKPoint centre, float radius, int count, float length, float width, Func<int, SKColor> color)
    {
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round };
        for (int i = 0; i < count; i++)
        {
            float turn = (float)i / count;
            paint.Color = color(i);
            canvas.DrawLine(OnClock(centre, radius - length, turn), OnClock(centre, radius, turn), paint);
        }
    }
}
