using System.Text.Json;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Rendering.Scenes;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>The living deck (T-23): scenes behind the keys.</summary>
public class DeckSceneTests
{
    public static IEnumerable<object[]> Kinds() => Enum.GetValues<DeckSceneKind>().Select(k => new object[] { k });

    private static SKBitmap Draw(DeckScene scene, bool portrait = false)
    {
        var (width, height) = ButtonImageRenderer.PanelViewSize(portrait);
        var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        scene.DrawUnder(canvas);
        scene.DrawOver(canvas);
        return bitmap;
    }

    private static double Brightness(SKBitmap bitmap)
    {
        long sum = 0;
        var pixels = bitmap.Pixels;
        foreach (var p in pixels) sum += p.Red + p.Green + p.Blue;
        return sum / (3.0 * pixels.Length);
    }

    private static int Different(SKBitmap a, SKBitmap b) => a.Pixels.Zip(b.Pixels).Count(p => p.First != p.Second);

    private static byte[] Overlay()
    {
        using var bitmap = new SKBitmap(72, 72, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap))
        using (var white = new SKPaint { Color = SKColors.White })
            canvas.DrawRect(30, 30, 12, 12, white);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Theory, MemberData(nameof(Kinds))]
    public void EveryScene_FillsThePanel_AndMoves(DeckSceneKind kind)
    {
        foreach (bool portrait in new[] { false, true })
        {
            using var scene = DeckScene.Create(new DeckSceneModel { Kind = kind }, portrait, seed: 3);
            for (int i = 0; i < 10; i++) scene.Advance(0.1f);
            using var before = Draw(scene, portrait);
            for (int i = 0; i < 10; i++) scene.Advance(0.1f);
            using var after = Draw(scene, portrait);

            Assert.True(Brightness(before) > 3, $"{kind} is not just black");
            Assert.True(Different(before, after) > 300, $"{kind} moves");
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void NoScene_Flashes_EvenAtFullSpeedWithKeysHammered(DeckSceneKind kind)
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = kind, Speed = 400, Density = 400, FollowsLoad = true, FollowsCover = true }, seed: 5);
        scene.Load = 1f;
        double last = -1;
        for (int i = 0; i < 40; i++)
        {
            scene.Press(i % 15, 240, 136);
            scene.SetCover(i / 10 % 2 == 0 ? SKColors.White : SKColors.DarkBlue);   // another track every second
            scene.Advance(0.1f);
            using var frame = Draw(scene);
            double now = Brightness(frame);
            if (last >= 0) Assert.True(Math.Abs(now - last) < 255 * 0.10, $"{kind}: brightness went from {last:0} to {now:0} in one step");
            last = now;
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void TheColour_CanBeChosen(DeckSceneKind kind)
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = kind, ColorHex = "#FF0000", Density = 200 }, seed: 3);
        for (int i = 0; i < 12; i++) scene.Advance(0.25f);
        using var frame = Draw(scene);
        // what shines the most is in the chosen colour
        var brightest = frame.Pixels.OrderByDescending(p => p.Red + p.Green + p.Blue).Take(200).ToList();
        Assert.True(brightest.Average(p => p.Red) > brightest.Average(p => p.Blue), $"{kind}");
    }

    [Fact]
    public void ANewColourOrSpeed_CarriesOn_AnotherKindDoesNot()
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = DeckSceneKind.Rain }, seed: 1);
        Assert.True(scene.TryUpdate(new DeckSceneModel { Kind = DeckSceneKind.Rain, Speed = 200, Density = 25 }));
        Assert.True(scene.TryUpdate(new DeckSceneModel { Kind = DeckSceneKind.Rain, Density = 400 }));
        scene.Advance(0.1f);
        using var frame = Draw(scene);
        Assert.False(scene.TryUpdate(new DeckSceneModel { Kind = DeckSceneKind.Snow }));
    }

    [Theory]
    [InlineData(-5, "nonsense")]
    [InlineData(100000, "")]
    [InlineData(0, null)]
    public void ValuesFromAForeignFile_AreKeptWithinLimits(int value, string? color)
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = DeckSceneKind.Stars, Speed = value, Density = value, ColorHex = color! }, seed: 1);
        scene.Advance(float.NaN);
        scene.Advance(1000);
        using var frame = Draw(scene);
        Assert.True(Brightness(frame) > 0);
    }

    [Fact]
    public void APressedKey_SendsARing_ThatGoesAway_UnlessSwitchedOff()
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = DeckSceneKind.Stars, Density = 25 }, seed: 1);
        scene.Press(7, 240, 136);
        scene.Advance(0.1f);
        using (var ring = new SKBitmap(480, 272))
        {
            using var canvas = new SKCanvas(ring);
            canvas.Clear(SKColors.Black);
            scene.DrawOver(canvas);
            Assert.True(Brightness(ring) > 0);
        }

        for (int i = 0; i < 10; i++) scene.Advance(0.1f);
        AssertNoRing(scene);

        scene.TryUpdate(new DeckSceneModel { Kind = DeckSceneKind.Stars, Ripples = false });
        scene.Press(7, 240, 136);
        AssertNoRing(scene);

        static void AssertNoRing(DeckScene s)
        {
            using var over = new SKBitmap(480, 272);
            using var canvas = new SKCanvas(over);
            canvas.Clear(SKColors.Black);
            s.DrawOver(canvas);
            Assert.Equal(0, Brightness(over));
        }
    }

    [Fact]
    public void TheDeck_SendsOnePanelPerStep_WithTheLabelsOnTop_AndDarkerUnderThem()
    {
        var sent = new List<byte[]>();
        using var deck = new PanoramaDeck(sent.Add, useTimer: false);
        deck.SetOverlay(0, Overlay());
        deck.SetScene(new DeckSceneModel { Kind = DeckSceneKind.Waves });
        Assert.True(deck.IsAnimated);
        Assert.Single(sent);

        for (int i = 0; i < 5; i++) deck.Tick();
        Assert.Equal(6, sent.Count);

        using var panel = SKBitmap.Decode(sent[^1]);
        Assert.Equal((480, 272), (panel.Width, panel.Height));
        Assert.True(panel.GetPixel(36, 36).Green > 200, "the label is on top");

        // the water between the keys against the water under the labelled key, at the same height
        double under = Enumerable.Range(10, 50).Average(x => (double)panel.GetPixel(x, 66).Blue);
        double beside = Enumerable.Range(112, 50).Average(x => (double)panel.GetPixel(x, 66).Blue);
        Assert.True(under < beside, $"{under} < {beside}");
    }

    [Fact]
    public void AChangedColour_DoesNotSendAPictureByItself()
    {
        var sent = new List<byte[]>();
        using var deck = new PanoramaDeck(sent.Add, useTimer: false);
        deck.SetScene(new DeckSceneModel { Kind = DeckSceneKind.Rain });
        for (int speed = 100; speed < 200; speed += 10) deck.SetScene(new DeckSceneModel { Kind = DeckSceneKind.Rain, Speed = speed });
        Assert.Single(sent);   // a dragged slider must not flood the keypad
    }

    [Fact]
    public void NothingIsDrawn_WhileNobodySeesIt_OrTheDeckSleeps()
    {
        int sent = 0;
        bool watched = false;
        using var deck = new PanoramaDeck(_ => sent++, useTimer: false, isWatched: () => watched);
        deck.SetScene(new DeckSceneModel());
        sent = 0;

        deck.Tick();
        Assert.Equal(0, sent);
        watched = true;
        deck.Tick();
        Assert.Equal(1, sent);
        deck.SetPaused(true);
        deck.Tick();
        Assert.Equal(1, sent);
    }

    [Fact]
    public void AWallpaper_TakesThePlaceOfAScene_AndStopEndsIt()
    {
        var sent = new List<byte[]>();
        using var deck = new PanoramaDeck(sent.Add, useTimer: false);
        deck.SetScene(new DeckSceneModel());
        deck.SetSource(new[] { ButtonImageRenderer.GetBlankPanoramicJpeg() });
        Assert.False(deck.IsAnimated);
        deck.SetScene(new DeckSceneModel());
        deck.Stop();
        Assert.False(deck.HasSource);
        sent.Clear();
        deck.Tick();
        deck.Refresh();
        Assert.Empty(sent);
    }

    [Fact]
    public void AWallpaperStartedWhileTheDeckSleeps_PlaysAfterItWakes()
    {
        int sent = 0;
        using var deck = new PanoramaDeck(_ => Interlocked.Increment(ref sent));
        deck.SetPaused(true);
        deck.SetScene(new DeckSceneModel(), fps: 30);
        deck.SetPaused(false);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref sent) >= 3, 5000));
    }

    [Fact]
    public void TheScene_IsKeptInTheProfile_AndAbsentWithoutOne()
    {
        var profile = ProfileModel.CreateEmpty("x");
        Assert.DoesNotContain("\"Scene\"", JsonSerializer.Serialize(profile));

        profile.WallpaperMode = DeckWallpaperMode.Scene;
        profile.Scene = new DeckSceneModel { Kind = DeckSceneKind.Embers, Speed = 150, ColorHex = "#112233", LightsFollow = true, Ripples = false };
        string json = JsonSerializer.Serialize(profile);
        Assert.Contains("\"Embers\"", json);
        var back = JsonSerializer.Deserialize<ProfileModel>(json)!;
        Assert.Equal(DeckWallpaperMode.Scene, back.WallpaperMode);
        Assert.Equal((DeckSceneKind.Embers, 150, "#112233", true, false),
            (back.Scene!.Kind, back.Scene.Speed, back.Scene.ColorHex, back.Scene.LightsFollow, back.Scene.Ripples));
    }

    [Theory, MemberData(nameof(Kinds))]
    public void TheThumbnail_IsAPicture(DeckSceneKind kind)
    {
        using var picture = SKBitmap.Decode(DeckSceneThumbnail.RenderPng(kind));
        Assert.Equal((DeckSceneThumbnail.Width, DeckSceneThumbnail.Height), (picture.Width, picture.Height));
        Assert.True(Brightness(picture) > 3);
    }
}
