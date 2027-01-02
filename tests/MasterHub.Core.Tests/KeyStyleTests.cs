using System.Text.Json;
using MasterHub.Core.Actions;
using MasterHub.Core.Editing;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>Background styles, frame, badge and mirrored picture of a key (T-21 c/e).</summary>
public sealed class KeyStyleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_style_" + Guid.NewGuid().ToString("N"));

    public KeyStyleTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static SKBitmap Draw(KeyStyleModel? style, string background = "#2050A0", string? picture = null) =>
        SKBitmap.Decode(ButtonImageRenderer.RenderCustomKeyJpeg(
            DeckActionType.Hotkey, 1, "", "", background, "#FFFFFF", picture, style: style));

    private static int Brightness(SKColor c) => c.Red + c.Green + c.Blue;

    private static bool Near(SKColor c, byte r, byte g, byte b) =>
        Math.Abs(c.Red - r) < 40 && Math.Abs(c.Green - g) < 40 && Math.Abs(c.Blue - b) < 40;

    [Fact]
    public void NoStyle_AndAnEmptyStyle_DrawTheSameKey() =>
        Assert.Equal(Draw(null).Bytes, Draw(new KeyStyleModel()).Bytes);

    [Fact]
    public void Gradient_IsLighterAtTheTop()
    {
        using var key = Draw(new KeyStyleModel { Background = KeyBackgroundStyle.Gradient });

        Assert.True(Brightness(key.GetPixel(36, 8)) > Brightness(key.GetPixel(36, 64)) + 40);
    }

    [Fact]
    public void Glass_LightensOnlyTheUpperHalf()
    {
        using var flat = Draw(null);
        using var glass = Draw(new KeyStyleModel { Background = KeyBackgroundStyle.Glass });

        Assert.True(Brightness(glass.GetPixel(36, 8)) > Brightness(flat.GetPixel(36, 8)) + 40);
        Assert.InRange(Brightness(glass.GetPixel(36, 60)) - Brightness(flat.GetPixel(36, 60)), -8, 8);
    }

    [Fact]
    public void Outline_IsABlackKey_WithARingInItsColour()
    {
        using var key = Draw(new KeyStyleModel { Background = KeyBackgroundStyle.Outline });

        Assert.True(Near(key.GetPixel(36, 36), 0, 0, 0));
        Assert.True(Near(key.GetPixel(3, 36), 0x20, 0x50, 0xA0));
    }

    [Theory]
    [InlineData(KeyPatternKind.Dots)]
    [InlineData(KeyPatternKind.Stripes)]
    [InlineData(KeyPatternKind.Grid)]
    [InlineData(KeyPatternKind.Checks)]
    public void APattern_IsFaint_LighterOnADarkKey_DarkerOnALightOne(KeyPatternKind pattern)
    {
        foreach (var (background, lighter) in new[] { ("#2050A0", true), ("#F0F0F0", false) })
        {
            using var plain = Draw(null, background);
            using var key = Draw(new KeyStyleModel { Pattern = pattern }, background);

            int marked = 0, wrongWay = 0, strongest = 0;
            for (int y = 10; y < 62; y++)
                for (int x = 10; x < 62; x++)
                {
                    int change = Brightness(key.GetPixel(x, y)) - Brightness(plain.GetPixel(x, y));
                    if (!lighter) change = -change;
                    if (change > 25) marked++;
                    if (change < -25) wrongWay++;
                    strongest = Math.Max(strongest, change);
                }

            Assert.InRange(marked, 52 * 52 / 20, 52 * 52 * 3 / 4);   // marks, and key left between them
            Assert.Equal(0, wrongWay);
            Assert.True(strongest < 220, $"{pattern} on {background}: {strongest}");
        }
    }

    [Fact]
    public void Frame_AndBadge_AreDrawn()
    {
        using var key = Draw(new KeyStyleModel { FrameColorHex = "#00FF00", BadgeText = "12345", BadgeColorHex = "#FF0000" });

        Assert.True(Near(key.GetPixel(3, 36), 0, 255, 0));
        Assert.True(Near(key.GetPixel(65, 9), 255, 0, 0) || Near(key.GetPixel(50, 9), 255, 0, 0));
        Assert.Equal("123", KeyStyleModel.Badge("12345"));
    }

    [Fact]
    public void Mirror_ReversesThePicture()
    {
        string path = Path.Combine(_dir, "halves.png");
        using (var source = new SKBitmap(72, 72))
        {
            using var canvas = new SKCanvas(source);
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, 36, 72, red);
            using var data = source.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }

        using var plain = Draw(null, picture: path);
        using var mirrored = Draw(new KeyStyleModel { MirrorPicture = true }, picture: path);

        Assert.True(Near(plain.GetPixel(8, 36), 255, 0, 0));
        Assert.True(Near(mirrored.GetPixel(8, 36), 0, 0, 255));
    }

    [Fact]
    public void AKeyWithoutExtras_HasNoStyleInItsProfile()
    {
        Assert.DoesNotContain("\"Style\"", JsonSerializer.Serialize(new KeyAssignmentModel()));

        var json = JsonSerializer.Serialize(new KeyAssignmentModel { Style = new KeyStyleModel { Background = KeyBackgroundStyle.Glass } });
        Assert.Contains("\"Glass\"", json);
        Assert.Equal(KeyBackgroundStyle.Glass, JsonSerializer.Deserialize<KeyAssignmentModel>(json)!.Style!.Background);
    }

    [Fact]
    public void PasteLook_CopiesTheStyle_AndAStyledKeyIsNotEmpty()
    {
        var from = new KeyAssignmentModel { Style = new KeyStyleModel { BadgeText = "A" } };
        var to = new KeyAssignmentModel();

        Assert.False(KeyEditing.IsEmpty(from));
        KeyEditing.PasteLook(from, to);

        Assert.Equal("A", to.Style!.BadgeText);
        Assert.NotSame(from.Style, to.Style);
    }

    private static byte[] Labelled(KeyEffectKind effect, bool pressed = false, string frame = "") =>
        ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.Hotkey, 1, "Mic", "on", "#2050A0", "#FFFFFF", null, isPressed: pressed,
            style: new KeyStyleModel { Effect = effect, FrameColorHex = frame });

    [Fact]
    public void EachEffect_ChangesTheKey_AndDrawsItTheSameWayTwice()
    {
        var kinds = Enum.GetValues<KeyEffectKind>();
        Assert.Equal(kinds.Length, kinds.Select(k => Convert.ToBase64String(Labelled(k))).Distinct().Count());

        foreach (var kind in kinds)
        {
            byte[] first = Labelled(kind);
            ButtonImageRenderer.ClearCache();
            Assert.Equal(first, Labelled(kind));   // a redrawn key must not flicker
        }
    }

    [Theory]
    [InlineData(KeyEffectKind.Film)]
    [InlineData(KeyEffectKind.Glitch)]
    [InlineData(KeyEffectKind.Neon)]
    public void OnAWallpaper_TheEffectIsDrawn_AndTheWallpaperStaysVisible(KeyEffectKind effect)
    {
        using var plain = SKBitmap.Decode(ButtonImageRenderer.RenderOverlayPng(() => Labelled(KeyEffectKind.None)));
        using var key = SKBitmap.Decode(ButtonImageRenderer.RenderOverlayPng(() => Labelled(effect)));

        Assert.NotEqual(plain.Bytes, key.Bytes);
        double alpha = 0;
        for (int y = 0; y < 72; y++)
            for (int x = 0; x < 72; x++) alpha += key.GetPixel(x, y).Alpha / 255.0;
        Assert.InRange(alpha / (72 * 72), 0.05, 0.6);
    }

    [Fact]
    public void TheNeonTube_TakesTheFrameColour_AndGivesWayToThePressedRing()
    {
        using var key = SKBitmap.Decode(Labelled(KeyEffectKind.Neon, frame: "#00FF00"));
        var tube = key.GetPixel(4, 36);
        Assert.True(tube.Green > tube.Red + 40 && tube.Green > tube.Blue + 40, tube.ToString());

        using var pressed = SKBitmap.Decode(Labelled(KeyEffectKind.Neon, pressed: true, frame: "#00FF00"));
        using var plain = SKBitmap.Decode(Labelled(KeyEffectKind.None, pressed: true));
        Assert.Equal(plain.GetPixel(3, 36), pressed.GetPixel(3, 36));
    }

    [Fact]
    public void AnEffect_IsSetByName_AndSavedByName()
    {
        var change = new MasterHub.Core.Api.ControlChange { Control = "keys.0", Style = new MasterHub.Core.Api.KeyStyleChange { Effect = "neon" } };
        var profile = new ProfileModel();
        Assert.True(MasterHub.Core.Api.ProfileValidator.Validate(new[] { change }).IsValid);
        MasterHub.Core.Api.ProfileValidator.Apply(profile, new[] { change });
        Assert.Contains("\"Effect\":\"Neon\"", JsonSerializer.Serialize(profile.Keys[0]));

        change.Style.Effect = "sepia";
        Assert.Contains("Glitch", string.Join(" ", MasterHub.Core.Api.ProfileValidator.Validate(new[] { change }).Errors));
    }
}
