using MasterHub.Core.Localization;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>The words the renderer writes on keys by itself, in the language of the app (keys <c>KeyWord_…</c>).</summary>
public static partial class ButtonImageRenderer
{
    private static string Word(string name) => LocalizationService.Instance.GetString("KeyWord_" + name, name.ToUpperInvariant());

    private static void DrawWord(SKCanvas canvas, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint) =>
        DrawLine(canvas, text, x, y, align, font, font.Typeface, paint);
}
