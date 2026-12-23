using System;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

public static partial class ButtonImageRenderer
{
    private const float RingWidthFraction = 3f / 72f;

    /// <summary>
    /// Draws the ring of a timer key over an already rendered key picture: a line along the edge that starts at the top and
    /// runs clockwise for <paramref name="fraction"/> (0 … 1) of the way, over a faint line all around. A PNG (the text a key
    /// adds to a wallpaper) stays a transparent PNG, anything else becomes a JPEG.
    /// </summary>
    public static byte[] WithTimerRing(byte[] keyPicture, double fraction, string? colorHex)
    {
        if (keyPicture == null || keyPicture.Length == 0) return keyPicture ?? Array.Empty<byte>();
        using var bitmap = TryDecode(keyPicture);
        if (bitmap == null) return keyPicture;

        int w = bitmap.Width, h = bitmap.Height;
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        using (var blit = new SKPaint())
            canvas.DrawBitmap(bitmap, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Nearest), blit);

        var color = SKColor.TryParse(colorHex, out var own) ? own : SKColors.White;
        float width = w * RingWidthFraction;
        float inset = width / 2f + w * (2f / 72f);   // inside the 2 px margin of a card
        float radius = w * (6f / 72f);
        var rect = new SKRect(inset, inset, w - inset, h - inset);
        float length = 2 * (rect.Width - 2 * radius) + 2 * (rect.Height - 2 * radius) + 2 * MathF.PI * radius;

        using (var track = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = color.WithAlpha(0x38) })
            canvas.DrawRoundRect(rect, radius, radius, track);

        float lit = (float)(Math.Clamp(fraction, 0, 1) * length);
        if (lit >= 0.5f)
        {
            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = color.WithAlpha(0xFF) };
            using var dash = lit >= length - 0.5f ? null : SKPathEffect.CreateDash(new[] { lit, length }, 0);
            line.PathEffect = dash;
#pragma warning disable CS0618 // as in the failure corner: SKPathBuilder has no stable API in this SkiaSharp yet
            using var path = new SKPath();
            path.MoveTo(rect.MidX, rect.Top);
            path.ArcTo(new SKPoint(rect.Right, rect.Top), new SKPoint(rect.Right, rect.MidY), radius);
            path.ArcTo(new SKPoint(rect.Right, rect.Bottom), new SKPoint(rect.MidX, rect.Bottom), radius);
            path.ArcTo(new SKPoint(rect.Left, rect.Bottom), new SKPoint(rect.Left, rect.MidY), radius);
            path.ArcTo(new SKPoint(rect.Left, rect.Top), new SKPoint(rect.MidX, rect.Top), radius);
            path.Close();
#pragma warning restore CS0618
            canvas.DrawPath(path, line);
        }

        using var image = surface.Snapshot();
        bool png = keyPicture.Length > 4 && keyPicture[0] == 0x89 && keyPicture[1] == 0x50;
        using var data = png ? image.Encode(SKEncodedImageFormat.Png, 100) : JpegEncoding.Encode(image, 100);
        return data.ToArray();
    }
}
