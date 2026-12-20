using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>With automatic size a long word on a key is made smaller, not cut in two.</summary>
public sealed class LongWordTests
{
    private static SKFont Font() => new(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 13.5f);

    [Theory]
    [InlineData("CLIPBOARD")]
    [InlineData("EIGENSCHAFTEN")]
    [InlineData("PRESSE-PAPIERS")]
    public void ALongWord_StaysOnOneLine(string word)
    {
        using var font = Font();

        float size = ButtonImageRenderer.SizeForWholeWords(word, font, 62);

        Assert.True(size < 13.5f);
        Assert.Equal(new[] { word }, ButtonImageRenderer.WrapTextLines(word, font, 62));
    }

    [Fact]
    public void ShortWords_KeepTheNormalSize_AndSoDoesAWordTooLongToRead()
    {
        using var font = Font();
        Assert.Equal(13.5f, ButtonImageRenderer.SizeForWholeWords("NEW TAB", font, 62));
        Assert.Equal(13.5f, ButtonImageRenderer.SizeForWholeWords(new string('W', 40), font, 62));
        Assert.Equal(13.5f, ButtonImageRenderer.SizeForWholeWords("", font, 62));
    }
}
