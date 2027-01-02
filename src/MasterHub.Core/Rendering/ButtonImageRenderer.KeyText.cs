using System;
using System.Collections.Generic;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>The draw steps of a key's title and subtitle: split into lines, sized to fit, placed and drawn.</summary>
public static partial class ButtonImageRenderer
{
    private const float MaxTextWidth = ButtonWidth - 10;

    /// <summary>One text of a key (title or subtitle), ready to be drawn. Sizes are in key pixels, not in the pixels of the surface.</summary>
    private sealed class KeyText
    {
        public List<string> Lines { get; } = new();
        public required string FontName { get; init; }
        public required SKTypeface Typeface { get; init; }
        public required bool IsBold { get; init; }
        public required bool IsItalic { get; init; }
        public float Size { get; set; }

        public SKColor Color { get; set; }
        public bool IsStruckThrough { get; set; }
        public string Alignment { get; set; } = "Center";
        public float OffsetX { get; set; }

        /// <summary>Baseline of the first line.</summary>
        public float StartY { get; set; }

        public bool IsEmpty => Lines.Count == 0;
        public float LineSpacing => Size * 1.25f;
        public float Height => Lines.Count * LineSpacing;
    }

    /// <param name="style">The style the lines are measured in.</param>
    /// <param name="isAutoSize">The text may shrink until its words and lines fit; a size chosen by the user is kept.</param>
    private static KeyText LayOutKeyText(string text, string fontName, SKFontStyle style, bool isBold, bool isItalic, float size, bool isAutoSize, bool wraps)
    {
        var block = new KeyText
        {
            FontName = fontName, Typeface = GetOrCreateTypeface(fontName, style), IsBold = isBold, IsItalic = isItalic, Size = size
        };
        if (string.IsNullOrWhiteSpace(text)) return block;

        if (wraps)
        {
            using var measureFont = new SKFont(WithGlyphFallback(block.Typeface, text, style), size);
            if (isAutoSize) block.Size = SizeForWholeWords(text, measureFont, MaxTextWidth);
            block.Lines.AddRange(WrapTextLines(text, measureFont, MaxTextWidth));
        }
        else
        {
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
                if (line.Trim() is { Length: > 0 } trimmed) block.Lines.Add(trimmed);
        }

        if (isAutoSize && !block.IsEmpty) ShrinkToWidth(block);
        return block;
    }

    private static void ShrinkToWidth(KeyText block)
    {
        using var font = new SKFont(ResolveTypeface(block.Lines[0], block.FontName, block.IsBold, block.IsItalic), block.Size);
        while (block.Size > 6.0f)
        {
            font.Size = block.Size;
            float widest = 0;
            foreach (var line in block.Lines) widest = Math.Max(widest, MeasureLine(line, font, block.Typeface));
            if (widest <= MaxTextWidth) break;
            block.Size -= 0.5f;
        }
    }

    /// <param name="position"><c>Top</c>, <c>Bottom</c> or <c>Center</c>.</param>
    /// <param name="inset">Keeps a text at the top or the bottom clear of a ring.</param>
    /// <param name="centerHeight">The height a centred text is centred in.</param>
    private static float KeyTextStart(KeyText block, string position, float inset, float centerHeight, int offsetY)
    {
        if (position.Equals("Top", StringComparison.OrdinalIgnoreCase)) return 4f + inset + block.Size * 0.88f + offsetY;
        if (position.Equals("Bottom", StringComparison.OrdinalIgnoreCase))
            return ButtonHeight - 4f - inset - ((block.Lines.Count - 1) * block.LineSpacing) - (block.Size * 0.12f) + offsetY;
        return (centerHeight - block.Height) / 2f + block.Size * 0.88f + offsetY;
    }

    private static void DrawKeyText(SKCanvas canvas, KeyText block, float scale)
    {
        if (block.IsEmpty) return;
        using var paint = new SKPaint { Style = SKPaintStyle.Fill, Color = block.Color, IsAntialias = true, IsDither = true };

        var (align, x) = block.Alignment switch
        {
            "Left" => (SKTextAlign.Left, 6f),
            "Right" => (SKTextAlign.Right, ButtonWidth - 6f),
            _ => (SKTextAlign.Center, ButtonWidth / 2f)
        };
        x = (x + block.OffsetX) * scale;

        for (int i = 0; i < block.Lines.Count; i++)
        {
            string line = block.Lines[i];
            float y = (block.StartY + (i * block.LineSpacing)) * scale;
            if (y <= -block.Size * scale || y >= (ButtonHeight + block.Size) * scale) continue;   // off the key

            using var font = new SKFont(ResolveTypeface(line, block.FontName, block.IsBold, block.IsItalic), block.Size * scale);
            DrawLine(canvas, line, x, y, align, font, block.Typeface, paint);
            if (block.IsStruckThrough && !IsEmojiOrSymbol(line)) DrawStrike(canvas, block, line, font, x, y, scale);
        }
    }

    private static void DrawStrike(SKCanvas canvas, KeyText block, string line, SKFont font, float x, float y, float scale)
    {
        float width = MeasureLine(line, font, block.Typeface);
        float left = block.Alignment switch
        {
            "Left" => x,
            "Right" => x - width,
            _ => x - (width / 2f)
        };
        float strikeY = y - (block.Size * scale * 0.32f);
        using var paint = new SKPaint
        {
            Color = block.Color,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Clamp(block.Size * scale * 0.09f, 1f * scale, 2f * scale),
            IsAntialias = true
        };
        canvas.DrawLine(left, strikeY, left + width, strikeY, paint);
    }
}
