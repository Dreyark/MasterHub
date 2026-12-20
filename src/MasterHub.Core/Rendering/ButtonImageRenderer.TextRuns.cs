using System.Collections.Generic;
using System.Linq;
using System.Text;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// Lines that no single font can draw, such as "✕ Błąd": the symbol font lacks the Polish letters and the text font lacks
/// the symbol. Such a line is drawn piece by piece; every other line is drawn exactly as before, in one call.
/// </summary>
public static partial class ButtonImageRenderer
{
    /// <summary>The pieces of <paramref name="text"/> and the font of each: <paramref name="own"/> where it has the character.</summary>
    internal static List<(string Text, SKTypeface Typeface)> TextRuns(string text, SKTypeface own)
    {
        var runs = new List<(string, SKTypeface)>();
        var piece = new StringBuilder();
        var current = own;

        using var style = new SKFontStyle((SKFontStyleWeight)own.FontWeight, SKFontStyleWidth.Normal, own.FontSlant);
        foreach (var rune in text.EnumerateRunes())
        {
            // spaces and joiners stay with what comes before them
            bool neutral = Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) || rune.Value is 0x200D or 0xFE0E or 0xFE0F;
            var typeface = neutral ? current
                : HasGlyph(own, rune.Value) ? own
                : new[] { s_symbolTypeface, s_emojiTypeface }.FirstOrDefault(t => HasGlyph(t, rune.Value))
                  ?? WithGlyphFallback(own, rune.ToString(), style);

            if (typeface != current && piece.Length > 0)
            {
                runs.Add((piece.ToString(), current));
                piece.Clear();
            }
            current = typeface;
            piece.Append(rune.ToString());
        }

        if (piece.Length > 0) runs.Add((piece.ToString(), current));
        return runs;
    }

    // "emoji style" marks draw nothing by themselves, but without text shaping they come out as an empty box
    private static string WithoutStyleMarks(string text) => text.Replace("\uFE0F", "").Replace("\uFE0E", "");

    private static float MeasureLine(string text, SKFont font, SKTypeface own)
    {
        text = WithoutStyleMarks(text);
        if (Covers(font.Typeface, text)) return font.MeasureText(text);

        float width = 0;
        foreach (var (piece, typeface) in TextRuns(text, own))
        {
            using var pieceFont = new SKFont(typeface, font.Size) { ScaleX = font.ScaleX, Edging = font.Edging, Subpixel = font.Subpixel };
            width += pieceFont.MeasureText(piece);
        }
        return width;
    }

    private static void DrawLine(SKCanvas canvas, string text, float x, float y, SKTextAlign align, SKFont font, SKTypeface own, SKPaint paint)
    {
        text = WithoutStyleMarks(text);
        if (Covers(font.Typeface, text))
        {
            canvas.DrawText(text, x, y, align, font, paint);
            return;
        }

        float left = align switch
        {
            SKTextAlign.Right => x - MeasureLine(text, font, own),
            SKTextAlign.Center => x - MeasureLine(text, font, own) / 2f,
            _ => x
        };
        foreach (var (piece, typeface) in TextRuns(text, own))
        {
            using var pieceFont = new SKFont(typeface, font.Size) { ScaleX = font.ScaleX, Edging = font.Edging, Subpixel = font.Subpixel };
            canvas.DrawText(piece, left, y, SKTextAlign.Left, pieceFont, paint);
            left += pieceFont.MeasureText(piece);
        }
    }
}
