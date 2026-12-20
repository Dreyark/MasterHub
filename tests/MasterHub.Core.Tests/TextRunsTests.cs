using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>A symbol next to Polish letters: every piece of the line gets a font that has its characters.</summary>
public sealed class TextRunsTests
{
    [Theory]
    [InlineData("✕ Błąd")]
    [InlineData("⟳ Odśwież")]
    [InlineData("✋ Czeka na zgodę")]
    public void EveryCharacter_HasAGlyphInItsPiece(string text)
    {
        using var own = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);

        var runs = ButtonImageRenderer.TextRuns(text, own);

        Assert.Equal(text, string.Concat(runs.Select(r => r.Text)));
        foreach (var (piece, typeface) in runs)
            foreach (var rune in piece.EnumerateRunes().Where(r => !System.Text.Rune.IsWhiteSpace(r)))
                Assert.True(ButtonImageRenderer.HasGlyph(typeface, rune.Value), $"{rune} in '{piece}' ({typeface.FamilyName})");
    }
}
