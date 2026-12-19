using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// The dial layers on a deck without a dial: they are on the keys. Only the 15 squares of the panel show through the
/// case, so the layout is worked out first and then drawn as large as it can be:
/// <list type="bullet">
/// <item>words stay whole, one key holds one or more of them and a word that is slightly too wide is narrowed, not cut;</item>
/// <item>a short text (<see cref="MaxSpreadLetters"/>) is spread over the keys a few letters at a time, when that makes the letters clearly bigger.</item>
/// </list>
/// </summary>
public static partial class ButtonImageRenderer
{
    private const int Columns = 5, Rows = 3;

    private static readonly float[] KeyTextSizes = { 32, 28, 25, 22, 19, 16, 13, 11 };
    private const float KeyTextWidth = ButtonWidth - 4;
    private const float KeyTextSqueeze = 0.85f;      // slightly narrow letters: a size or two bigger for the same word
    private const float KeyTextMinSqueeze = 0.66f;   // as narrow as a long word may get before it is cut
    private const float KeyLineHeight = 1.15f;

    /// <summary>Letters on a key → their size and baseline, when a word is spread over keys.</summary>
    private static readonly (float Size, float Baseline)[] LetterSizes = { (54, 55), (40, 50), (32, 47) };

    /// <summary>
    /// Spreading words over keys cuts them: it is done only for a text this short (longer ones read like a crossword),
    /// and only when the letters get clearly bigger. A longer text is cut at its spaces only.
    /// </summary>
    private const int MaxSpreadLetters = 12;
    private const float SpreadGain = 1.35f;

    /// <summary>A notification: all 15 keys, the title on the top row, the text below it (or in the middle).</summary>
    public static IReadOnlyDictionary<int, byte[]> RenderDeckMessage(string title, string text, string? colorHex)
    {
        var accent = AccentOf(colorHex);
        var keys = new Dictionary<int, byte[]>();

        bool hasTitle = !string.IsNullOrWhiteSpace(title);
        if (hasTitle) PlaceText(keys, title, 0, 1, accent, TitleColor(accent));
        PlaceText(keys, text, hasTitle ? 1 : 0, hasTitle ? Rows - 1 : Rows, accent, SKColors.White);

        byte[] background = RenderKeyText(Array.Empty<string>(), accent, SKColors.White, KeyTextSizes[^1]);
        for (int key = 0; key < Columns * Rows; key++) keys.TryAdd(key, background);
        return keys;
    }

    /// <summary>A status, which stays: only as many keys of the top row as it needs, from the left.</summary>
    public static IReadOnlyDictionary<int, byte[]> RenderStatusKeys(string title, string text, string? colorHex)
    {
        var accent = AccentOf(colorHex);
        var keys = new Dictionary<int, byte[]>();

        if (!string.IsNullOrWhiteSpace(title))
        {
            var head = FitToKeys(title, 2, spread: false);
            foreach (var lines in head.Parts) keys[keys.Count] = RenderKeyText(lines, accent, TitleColor(accent), head.Size);
        }

        var body = FitToKeys(text, Columns - keys.Count, spread: false);
        foreach (var lines in body.Parts) keys[keys.Count] = RenderKeyText(lines, accent, SKColors.White, body.Size);
        return keys;
    }

    /// <summary>The text of a question, on the two rows above the answers.</summary>
    public static IReadOnlyDictionary<int, byte[]> RenderQuestionKeys(string question, string? colorHex)
    {
        var keys = new Dictionary<int, byte[]>();
        PlaceText(keys, question, 0, Rows - 1, AccentOf(colorHex), SKColors.White);
        return keys;
    }

    private static SKColor AccentOf(string? colorHex) => SKColor.TryParse(colorHex, out var parsed) ? parsed : DefaultOverlayColor;

    private static SKColor TitleColor(SKColor accent) =>
        new((byte)((accent.Red + 510) / 3), (byte)((accent.Green + 510) / 3), (byte)((accent.Blue + 510) / 3));

    private static SKColor MessageBackground(SKColor accent) =>
        new((byte)(accent.Red * 0.3f), (byte)(accent.Green * 0.3f), (byte)(accent.Blue * 0.3f));

    // Both layouts are worked out; the one that reads better is drawn.
    private static void PlaceText(Dictionary<int, byte[]> keys, string text, int firstRow, int rowCount, SKColor accent, SKColor color)
    {
        var whole = FitToKeys(text, Columns * rowCount, spread: true);
        var spread = SpreadLetters(text, rowCount);

        if (spread != null && LetterSizes[spread.Max(r => r.PerKey) - 1].Size >= whole.Size * SpreadGain)
        {
            int top = firstRow + (rowCount - spread.Count) / 2;
            for (int r = 0; r < spread.Count; r++)
            {
                var (cells, perKey) = spread[r];
                int first = (top + r) * Columns + (Columns - cells.Count) / 2;
                for (int i = 0; i < cells.Count; i++)
                {
                    if (cells[i] is { } letters) keys[first + i] = RenderBigLetters(letters, accent, color, LetterSizes[perKey - 1]);
                }
            }

            return;
        }

        int rows = (whole.Parts.Count + Columns - 1) / Columns;
        int start = firstRow + (rowCount - rows) / 2;
        for (int i = 0; i < whole.Parts.Count; i += Columns)
        {
            int count = Math.Min(Columns, whole.Parts.Count - i);
            int first = (start + i / Columns) * Columns + (Columns - count) / 2;   // centred in its row
            for (int k = 0; k < count; k++) keys[first + k] = RenderKeyText(whole.Parts[i + k], accent, color, whole.Size);
        }
    }

    // ── a short text in big letters ─────────────────────────────────────────────────────────

    /// <summary>
    /// The text a few letters to a key, with the fewest letters per key that fits in <paramref name="rowCount"/> rows. A
    /// word never goes over two rows; words on one row have an empty key between them (<c>null</c>).
    /// </summary>
    /// <returns><c>null</c> when the text is too long for this.</returns>
    private static List<(List<string?> Cells, int PerKey)>? SpreadLetters(string text, int rowCount)
    {
        var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(TextElements).ToList();
        if (words.Count == 0 || words.Sum(w => w.Count) > MaxSpreadLetters) return null;

        for (int level = 1; level <= LetterSizes.Length; level++)
        {
            var rows = new List<(List<string?> Cells, int PerKey)>();
            bool fits = true;
            foreach (var letters in words)
            {
                int perKey = Math.Max(level, (letters.Count + Columns - 1) / Columns);
                if (perKey > LetterSizes.Length) return null;

                var cells = letters.Chunk(perKey).Select(c => (string?)string.Concat(c)).ToList();
                if (rows.Count > 0 && rows[^1].PerKey == perKey && rows[^1].Cells.Count + 1 + cells.Count <= Columns)
                {
                    rows[^1].Cells.Add(null);   // the space between the two words
                    rows[^1].Cells.AddRange(cells);
                }
                else rows.Add((cells, perKey));

                if (rows.Count > rowCount) { fits = false; break; }
            }

            if (fits) return rows;
        }

        return null;
    }

    private static List<string> TextElements(string word)
    {
        var elements = new List<string>();
        var walk = System.Globalization.StringInfo.GetTextElementEnumerator(word);
        while (walk.MoveNext()) elements.Add(walk.GetTextElement());
        return elements;
    }

    // the baseline is the same on every key, so the letters of a word stand on one line
    private static byte[] RenderBigLetters(string letters, SKColor accent, SKColor color, (float Size, float Baseline) look)
    {
        using var surface = SKSurface.Create(new SKImageInfo(ButtonWidth, ButtonHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(MessageBackground(accent));

        using var font = KeyFont(letters, look.Size);
        float wide = font.MeasureText(letters);
        if (wide > KeyTextWidth) font.ScaleX *= KeyTextWidth / wide;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(letters, ButtonWidth / 2f, look.Baseline, SKTextAlign.Center, font, paint);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    // ── whole words ─────────────────────────────────────────────────────────────────────────

    private static int LinesAt(float size) => Math.Max(1, (int)((ButtonHeight - 4) / (size * KeyLineHeight)));

    private static SKFont KeyFont(string text, float size) =>
        new(ResolveTypeface(text, null), size) { ScaleX = KeyTextSqueeze, Edging = SKFontEdging.Antialias, Subpixel = true };

    private static byte[] RenderKeyText(IReadOnlyList<string> lines, SKColor accent, SKColor color, float size)
    {
        using var surface = SKSurface.Create(new SKImageInfo(ButtonWidth, ButtonHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(MessageBackground(accent));

        using var paint = new SKPaint { Color = color, IsAntialias = true };
        float y = ButtonHeight / 2f - lines.Count * size * KeyLineHeight / 2f + size * 0.92f;
        foreach (string line in lines)
        {
            using var font = KeyFont(line, size);   // line by line: a font that has Japanese may lack Polish
            float wide = font.MeasureText(line);
            if (wide > KeyTextWidth) font.ScaleX *= KeyTextWidth / wide;
            canvas.DrawText(line, ButtonWidth / 2f, y, SKTextAlign.Center, font, paint);
            y += size * KeyLineHeight;
        }

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    /// <summary>
    /// The largest text size at which the words fit the keys without cutting one; at the smallest size a long word is
    /// cut and what does not fit ends with an ellipsis. With <paramref name="spread"/> the text takes as many keys as it
    /// can (a line a key first), otherwise as few as it can. Each part is the lines of one key.
    /// </summary>
    private static (List<string[]> Parts, float Size) FitToKeys(string text, int keys, bool spread)
    {
        foreach (float size in KeyTextSizes)
        {
            var lines = WrapForKeys(text, size, out bool cutAWord);
            if (cutAWord) continue;

            for (int perKey = spread ? 1 : LinesAt(size); perKey <= LinesAt(size); perKey++)
            {
                if ((lines.Count + perKey - 1) / perKey <= keys) return (lines.Chunk(perKey).ToList(), size);
            }
        }

        float smallest = KeyTextSizes[^1];
        var rest = WrapForKeys(text, smallest, out _).Chunk(LinesAt(smallest)).ToList();
        if (rest.Count > keys)
        {
            rest = rest.Take(keys).ToList();
            if (rest.Count > 0) rest[^1][^1] = rest[^1][^1].TrimEnd() + "…";
        }

        return (rest, smallest);
    }

    // Lines as wide as a key. A word a little wider than that keeps its own line and is narrowed when drawn. Text without
    // spaces (Japanese, Chinese) breaks between characters; so does a word too long even narrowed, which is reported so
    // that a smaller size can be tried.
    private static List<string> WrapForKeys(string text, float size, out bool cutAWord)
    {
        using var font = KeyFont(text ?? "", size);
        float narrowed = KeyTextWidth * KeyTextSqueeze / KeyTextMinSqueeze;

        cutAWord = false;
        var lines = new List<string>();
        string current = "";
        foreach (string word in (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string joined = current.Length == 0 ? word : current + " " + word;
            if (font.MeasureText(joined) <= KeyTextWidth) { current = joined; continue; }

            if (current.Length > 0) lines.Add(current);
            current = "";

            bool breaksAnywhere = word.Any(c => c >= '\u2E80');
            if (font.MeasureText(word) <= (breaksAnywhere ? KeyTextWidth : narrowed)) { current = word; continue; }

            if (!breaksAnywhere) cutAWord = true;
            foreach (string letter in TextElements(word))
            {
                if (current.Length > 0 && font.MeasureText(current + letter) > KeyTextWidth) { lines.Add(current); current = ""; }
                current += letter;
            }
        }

        if (current.Length > 0) lines.Add(current);
        return lines;
    }
}
