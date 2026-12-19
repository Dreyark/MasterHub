using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>
/// A deck with no saved profile starts dark: every LED off, the LCDs backlit and black. (The empty profile is what the app falls back to
/// when there is none.)
/// </summary>
public sealed class BlankDeckTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_blank_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static void AssertDark(ProfileModel p)
    {
        // base edge light
        Assert.Equal("#000000", p.LedColorHex);
        Assert.Equal(0, p.BaseBrightness);

        // faders and knobs: no colour, no brightness
        Assert.All(p.Sliders, s => { Assert.Equal("#000000", s.ColorHex); Assert.Equal(0, s.Brightness); });
        Assert.Equal(3, p.Knobs.Count);
        Assert.All(p.Knobs, k => { Assert.Equal("#000000", k.ColorHex); Assert.Equal(0, k.Brightness); Assert.Equal(KnobLedMode.Static, k.LedMode); });

        // the LCDs: backlit (a backlight of 0 locks the module) and showing black
        Assert.Equal(100, p.KeypadBrightness);
        Assert.Equal(15, p.Keys.Count);
        Assert.All(p.Keys, k => { Assert.Equal(DeckActionType.None, k.Action); Assert.Equal("#000000", k.BackgroundColorHex); });
        Assert.NotNull(p.Dial);
        Assert.Equal(100, p.Dial!.Brightness);
        Assert.Equal("#000000", p.Dial.ColorHex);
        Assert.True(string.IsNullOrEmpty(p.Dial.ImagePath));
    }

    [Fact]
    public void AnEmptyProfile_IsADarkDeck() => AssertDark(ProfileModel.CreateEmpty("Mine"));

    [Fact]
    public void WithNoSavedProfile_TheAppFallsBackToTheDarkDeck()
    {
        var service = new ProfileService(_dir, new SecretProtectionService());

        var profile = service.GetActiveProfile();          // nothing is saved yet: the default one is made

        Assert.True(profile.IsDefault);
        AssertDark(profile);
    }

    [Fact]
    public void ABlackKeyWithNothingOnIt_IsPlainBlack_EvenAtTheEdges()
    {
        byte[] jpeg = ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.None, 1, "", "", "#000000", null, null);
        using var bitmap = SKBitmap.Decode(jpeg);

        Assert.Equal(72, bitmap.Width);
        int brightest = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                brightest = Math.Max(brightest, Math.Max(c.Red, Math.Max(c.Green, c.Blue)));
            }

        Assert.True(brightest <= 3, $"an empty key must be black, the brightest pixel is {brightest}");
    }

    [Fact]
    public void AKeyThatHasSomethingOnIt_KeepsItsCardOutline()
    {
        static int EdgeBrightness(byte[] jpeg)
        {
            using var bitmap = SKBitmap.Decode(jpeg);
            int max = 0;
            for (int i = 0; i < bitmap.Width; i++)
            {
                var c = bitmap.GetPixel(i, 2);                                  // the outline runs along the top edge
                max = Math.Max(max, Math.Max(c.Red, Math.Max(c.Green, c.Blue)));
            }
            return max;
        }

        // an action, or a label, makes it a normal card again
        Assert.True(EdgeBrightness(ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.MediaPlayPause, 1, null, null, "#000000", null, null)) >= 10);
        Assert.True(EdgeBrightness(ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.None, 1, "Hi", "", "#000000", null, null)) >= 10);
        // and an empty key on a coloured background is a card too: only black-on-black counts as "nothing"
        Assert.True(EdgeBrightness(ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.None, 1, "", "", "#223344", null, null)) >= 10);
    }
}
