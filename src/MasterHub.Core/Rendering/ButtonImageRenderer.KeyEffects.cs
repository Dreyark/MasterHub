using System;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// Effects on the whole key (T-21): an old film, a disturbed picture and a neon tube. They are part of the still picture, so an
/// animation can run on top. On a wallpaper or a living deck the key is transparent: there the effect changes what the key draws and
/// lies as a see-through layer over what is behind it.
/// </summary>
public static partial class ButtonImageRenderer
{
    private static readonly SKColor NeonPink = new(0xFF, 0x3D, 0xB8);

    /// <summary>Effects on the finished background, picture and text; the ring and the badge are drawn after them and stay clear.</summary>
    private static void ApplyKeyEffect(SKSurface surface, KeyFrame frame, KeyEffectKind effect, bool overlay, float scale)
    {
        if (effect is not (KeyEffectKind.Film or KeyEffectKind.Glitch)) return;

        var canvas = surface.Canvas;
        canvas.Save();
        if (!overlay) frame.Clip(canvas);
        if (effect == KeyEffectKind.Film) DrawFilm(surface, frame.Bounds, scale);
        else DrawGlitch(surface, frame.Bounds, scale);
        canvas.Restore();
    }

    /// <summary>Faded warm colours, dark corners, grain and a few scratches.</summary>
    private static void DrawFilm(SKSurface surface, SKRect all, float scale)
    {
        var canvas = surface.Canvas;

        // most of the colour goes, a warm tone comes
        using (var picture = surface.Snapshot())
        using (var fade = SKColorFilter.CreateColorMatrix(new[]
               {
                   0.72f, 0.46f, 0.12f, 0, 0,
                   0.26f, 0.78f, 0.10f, 0, 0,
                   0.20f, 0.38f, 0.42f, 0, 0,
                   0, 0, 0, 1f, 0
               }))
        using (var repaint = new SKPaint { ColorFilter = fade, BlendMode = SKBlendMode.Src })
            canvas.DrawImage(picture, all, new SKSamplingOptions(SKFilterMode.Nearest), repaint);

        using (var warm = new SKPaint { Color = new SKColor(0xB0, 0x78, 0x38, 0x24) }) canvas.DrawRect(all, warm);

        // the same grain every time: a key that is redrawn must not flicker
        var random = new Random(24);
        using (var grain = new SKPaint())
            for (int i = 0; i < 420; i++)
            {
                byte alpha = (byte)random.Next(10, 46);
                grain.Color = random.Next(2) == 0 ? new SKColor(255, 240, 210, alpha) : new SKColor(0, 0, 0, alpha);
                canvas.DrawRect(random.Next((int)all.Width), random.Next((int)all.Height), scale, scale, grain);
            }

        using (var scratch = new SKPaint { Color = new SKColor(255, 244, 220, 0x50), StrokeWidth = 0.7f * scale, IsAntialias = true })
        {
            canvas.DrawLine(all.Width * 0.17f, 0, all.Width * 0.185f, all.Height, scratch);
            canvas.DrawLine(all.Width * 0.83f, all.Height * 0.28f, all.Width * 0.82f, all.Height, scratch);
        }

        using var corners = SKShader.CreateRadialGradient(new SKPoint(all.MidX, all.MidY), all.Width * 0.72f,
            new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 0x18), new SKColor(0, 0, 0, 0xD0) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
        using var vignette = new SKPaint { Shader = corners, IsDither = true };
        canvas.DrawRect(all, vignette);
    }

    /// <summary>Strips of the picture slide sideways, its red and blue part, and scan lines lie over it.</summary>
    private static void DrawGlitch(SKSurface surface, SKRect all, float scale)
    {
        int width = (int)all.Width, height = (int)all.Height;
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var source = new SKBitmap(info);
        if (!surface.ReadPixels(info, source.GetPixels(), source.RowBytes, 0, 0)) return;
        using var target = new SKBitmap(info);

        int split = (int)scale;
        var from = source.GetPixelSpan();
        var to = target.GetPixelSpan();
        for (int y = 0; y < height; y++)
        {
            int slide = (int)(GlitchSlide((float)y / height) * scale);
            for (int x = 0; x < width; x++)
            {
                int left = Offset(x - slide - split), middle = Offset(x - slide), right = Offset(x - slide + split), at = Offset(x);
                to[at] = from[left];
                to[at + 1] = from[middle + 1];
                to[at + 2] = from[right + 2];
                // no colour may be stronger than the alpha of its pixel
                to[at + 3] = Math.Max(from[left + 3], Math.Max(from[middle + 3], from[right + 3]));
            }

            int Offset(int x) => (y * width + (x % width + width) % width) * 4;
        }

        var canvas = surface.Canvas;
        using (var replace = new SKPaint { BlendMode = SKBlendMode.Src }) canvas.DrawBitmap(target, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), replace);

        // torn bits of colour in the strips: on a black key there is little else to disturb
        using (var bit = new SKPaint())
            foreach (var (x, y, length, color) in GlitchBits)
            {
                bit.Color = color;
                canvas.DrawRect(x * width, y * height, length * width, 2f * scale, bit);
            }

        using var line = new SKPaint { Color = new SKColor(0, 0, 0, 0x38) };
        for (float y = 0; y < height; y += 4f * scale) canvas.DrawRect(0, y, width, 1.5f * scale, line);
    }

    private static readonly (float X, float Y, float Length, SKColor Color)[] GlitchBits =
    {
        (0.08f, 0.11f, 0.26f, new SKColor(0x00, 0xE5, 0xFF, 0xB0)),
        (0.60f, 0.22f, 0.32f, new SKColor(0xFF, 0x2D, 0x6F, 0xB0)),
        (0.12f, 0.64f, 0.18f, new SKColor(0xFF, 0x2D, 0x6F, 0xB0)),
        (0.52f, 0.69f, 0.38f, new SKColor(0x00, 0xE5, 0xFF, 0xB0))
    };

    /// <summary>How many key pixels the strip at <paramref name="y"/> (0 … 1) is moved. The strips keep clear of where a title (middle) and a subtitle (bottom) stand.</summary>
    private static float GlitchSlide(float y) => y switch
    {
        >= 0.10f and < 0.15f => 7f,
        >= 0.21f and < 0.25f => -5f,
        >= 0.62f and < 0.68f => 6f,
        >= 0.68f and < 0.71f => -8f,
        >= 0.75f and < 0.78f => 4f,
        _ => 0f
    };

    /// <summary>The colour of the tube: the frame of the key, else its text when that is not plain white or grey, else pink.</summary>
    private static SKColor NeonColor(SKColor? ring, SKColor text) => ring ?? (IsColourful(text) ? text : NeonPink);

    private static bool IsColourful(SKColor c) => Math.Max(c.Red, Math.Max(c.Green, c.Blue)) - Math.Min(c.Red, Math.Min(c.Green, c.Blue)) >= 0x40;

    /// <summary>The light around the letters; the letters themselves are drawn over it as always.</summary>
    private static void DrawNeonTextGlow(SKCanvas canvas, KeyText block, SKColor tube, float scale)
    {
        if (block.IsEmpty) return;
        var own = block.Color;
        block.Color = IsColourful(own) ? own : tube;
        foreach (float reach in new[] { 4.5f, 1.8f })
        {
            using var blur = SKImageFilter.CreateBlur(reach * scale, reach * scale);
            using var layer = new SKPaint { ImageFilter = blur };
            canvas.SaveLayer(layer);
            DrawKeyText(canvas, block, scale);
            canvas.Restore();
        }
        block.Color = own;
    }

    private static void DrawNeonTube(SKCanvas canvas, KeyFrame frame, SKColor color, float scale)
    {
        var rect = frame.Bounds;
        rect.Inflate(-NeonInset * scale, -NeonInset * scale);
        float radius = 8f * scale;

        void Stroke(SKColor ink, float width, float blur)
        {
            using var filter = blur > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur * scale) : null;
            using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width * scale, Color = ink, IsAntialias = true, MaskFilter = filter };
            canvas.DrawRoundRect(rect, radius, radius, paint);
        }

        Stroke(color.WithAlpha(0xB0), 5f, 3f);
        Stroke(color.WithAlpha(0xFF), 2.6f, 0.6f);
        Stroke(Blend(color, SKColors.White, 0.78f), 1.1f, 0);   // the hot middle of the tube
    }

    /// <summary>Distance of the tube from the edge of the key: its light needs room.</summary>
    private const float NeonInset = 5f;
}
