using System.Linq;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>One emoji or symbol as a picture of its own (T-21), so a key can have it as its icon.</summary>
public static partial class ButtonImageRenderer
{
    /// <summary>The part of the picture the emoji fills; the library icons leave the same air around them.</summary>
    private const float EmojiFill = 0.74f;

    /// <summary>Without text shaping only a single character can be drawn: a flag or a family would come out as its parts.</summary>
    public static bool CanDrawEmoji(string? text) => EmojiTypeface(text) != null;

    /// <summary>A transparent square PNG, or <c>null</c> for what <see cref="CanDrawEmoji"/> refuses. A plain symbol takes the colour, an emoji has its own.</summary>
    public static byte[]? RenderEmojiPng(string? text, string colorHex, int side)
    {
        if (EmojiTypeface(text) is not { } typeface) return null;
        string glyph = WithoutStyleMarks(text!.Trim());

        using var font = new SKFont(typeface, side) { Edging = SKFontEdging.Antialias, Subpixel = true };
        font.MeasureText(glyph, out var bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        using var bitmap = new SKBitmap(new SKImageInfo(side, side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { IsAntialias = true, Color = SKColor.TryParse(colorHex, out var color) ? color : SKColors.White })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(side / 2f, side / 2f);
            canvas.Scale(side * EmojiFill / System.Math.Max(bounds.Width, bounds.Height));
            canvas.DrawText(glyph, -bounds.MidX, -bounds.MidY, SKTextAlign.Left, font, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKTypeface? EmojiTypeface(string? text)
    {
        string glyph = WithoutStyleMarks(text?.Trim() ?? "");
        var runes = glyph.EnumerateRunes().ToArray();
        if (runes.Length != 1 || !IsEmojiOrSymbol(glyph)) return null;
        return new[] { s_emojiTypeface, s_symbolTypeface }.FirstOrDefault(t => HasGlyph(t, runes[0].Value));
    }
}
