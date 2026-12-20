using System;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>The draw steps of a key's <see cref="KeyStyleModel"/>: background, pattern, ring and badge.</summary>
public static partial class ButtonImageRenderer
{
    private static void DrawKeyBackground(SKCanvas canvas, KeyFrame frame, SKColor color, KeyStyleModel? style, float scale)
    {
        var kind = style?.Background ?? KeyBackgroundStyle.Flat;
        var rect = frame.ContentRect;
        var top = new SKPoint(rect.MidX, rect.Top);

        using var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill, IsAntialias = true, IsDither = true };
        using SKShader? gradient = kind == KeyBackgroundStyle.Gradient
            ? SKShader.CreateLinearGradient(top, new SKPoint(rect.MidX, rect.Bottom),
                new[] { Blend(color, SKColors.White, 0.30f), Blend(color, SKColors.Black, 0.50f) }, SKShaderTileMode.Clamp)
            : null;

        if (gradient != null) paint.Shader = gradient;
        if (kind == KeyBackgroundStyle.Outline) paint.Color = SKColors.Black;
        canvas.DrawRoundRect(frame.Shape, paint);
        DrawKeyPattern(canvas, frame, paint.Color, style?.Pattern ?? KeyPatternKind.None, scale);

        if (kind != KeyBackgroundStyle.Glass) return;

        // glass: light falling on the upper half
        using var shine = SKShader.CreateLinearGradient(top, new SKPoint(rect.MidX, rect.MidY),
            new[] { new SKColor(255, 255, 255, 0x5A), new SKColor(255, 255, 255, 0x24), new SKColor(255, 255, 255, 0) },
            new[] { 0f, 0.6f, 1f }, SKShaderTileMode.Clamp);
        using var shinePaint = new SKPaint { Shader = shine, IsAntialias = true, IsDither = true };
        canvas.DrawRoundRect(frame.Shape, shinePaint);
    }

    /// <summary>Light marks on a dark key, dark ones on a light key; faint, so the label stays readable.</summary>
    private static void DrawKeyPattern(SKCanvas canvas, KeyFrame frame, SKColor background, KeyPatternKind kind, float scale)
    {
        if (kind == KeyPatternKind.None) return;

        var ink = IsLight(background) ? new SKColor(0, 0, 0, 0x30) : new SKColor(255, 255, 255, 0x38);
        using var paint = new SKPaint { Color = ink, IsAntialias = true };
        var rect = frame.ContentRect;
        float step = 12f * scale;

        canvas.Save();
        canvas.ClipRoundRect(frame.Shape, SKClipOperation.Intersect, antialias: true);
        switch (kind)
        {
            case KeyPatternKind.Dots:
                int row = 0;
                for (float y = rect.Top + step / 4f; y < rect.Bottom + step; y += step / 2f, row++)
                    for (float x = rect.Left + (row % 2 == 0 ? step / 4f : step * 0.75f); x < rect.Right + step; x += step)
                        canvas.DrawCircle(x, y, 1.6f * scale, paint);
                break;

            case KeyPatternKind.Stripes:
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = step * 0.35f;
                for (float x = rect.Left - rect.Height; x < rect.Right + step; x += step)
                    canvas.DrawLine(x, rect.Bottom, x + rect.Height, rect.Top, paint);
                break;

            case KeyPatternKind.Grid:
                // one path: where two lines cross the mark is not twice as strong
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = scale;
                using (var lines = new SKPathBuilder())
                {
                    for (float x = rect.Left + step / 2f; x < rect.Right; x += step) { lines.MoveTo(x, rect.Top); lines.LineTo(x, rect.Bottom); }
                    for (float y = rect.Top + step / 2f; y < rect.Bottom; y += step) { lines.MoveTo(rect.Left, y); lines.LineTo(rect.Right, y); }
                    using var path = lines.Detach();
                    canvas.DrawPath(path, paint);
                }
                break;

            case KeyPatternKind.Checks:
                paint.IsAntialias = false;   // no seams between the squares
                for (int r = 0; rect.Top + r * step < rect.Bottom; r++)
                    for (int c = r % 2; rect.Left + c * step < rect.Right; c += 2)
                        canvas.DrawRect(rect.Left + c * step, rect.Top + r * step, step, step, paint);
                break;
        }
        canvas.Restore();
    }

    private static bool IsLight(SKColor color) => 0.299f * color.Red + 0.587f * color.Green + 0.114f * color.Blue > 160;

    /// <summary>The ring the style asks for, or <c>null</c>. An outline key without its own frame colour takes the key's colour.</summary>
    private static SKColor? StyleRingColor(KeyStyleModel? style, SKColor background)
    {
        if (style == null) return null;
        if (SKColor.TryParse(style.FrameColorHex, out var frame)) return frame;
        if (style.Background != KeyBackgroundStyle.Outline) return null;
        return Math.Max(background.Red, Math.Max(background.Green, background.Blue)) >= 0x30 ? background : new SKColor(0x5A, 0x60, 0x78);
    }

    private static void DrawStyleRing(SKCanvas canvas, KeyFrame frame, SKColor color, float scale)
    {
        float width = 3f * scale;
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = color, IsAntialias = true };
        var rect = frame.ContentRect;
        rect.Inflate(-width / 2f, -width / 2f);   // the whole line stays on the key
        float radius = Math.Max(0, frame.Shape.Radii[0].X - width / 2f);
        canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    private static void DrawKeyBadge(SKCanvas canvas, KeyFrame frame, KeyStyleModel? style, float scale)
    {
        string text = KeyStyleModel.Badge(style?.BadgeText);
        if (text.Length == 0) return;

        var color = SKColor.TryParse(style!.BadgeColorHex, out var own) ? own : new SKColor(0xE5, 0x48, 0x4D);
        using var fontStyle = new SKFontStyle(SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        var typeface = WithGlyphFallback(GetOrCreateTypeface("Segoe UI", fontStyle), text, fontStyle);
        using var font = new SKFont(typeface, 10f * scale);

        float height = 15f * scale, margin = 3f * scale;
        float width = Math.Max(height, font.MeasureText(text) + 7f * scale);
        var rect = new SKRect(frame.ContentRect.Right - margin - width, frame.ContentRect.Top + margin,
            frame.ContentRect.Right - margin, frame.ContentRect.Top + margin + height);

        using var fill = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawRoundRect(rect, height / 2f, height / 2f, fill);

        // dark text on a light badge, white on a dark one
        using var ink = new SKPaint { Color = IsLight(color) ? SKColors.Black : SKColors.White, IsAntialias = true };
        canvas.DrawText(text, rect.MidX, rect.MidY + 3.6f * scale, SKTextAlign.Center, font, ink);
    }

    private static SKColor Blend(SKColor from, SKColor to, float amount) => new(
        (byte)(from.Red + (to.Red - from.Red) * amount),
        (byte)(from.Green + (to.Green - from.Green) * amount),
        (byte)(from.Blue + (to.Blue - from.Blue) * amount));
}
