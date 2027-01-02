using MasterHub.Core.Media;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Rendering.Scenes;
using MasterHub.Core.Security;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>What a living deck can follow (T-23): the load of the processor and the cover of what is played; and the user's own presets.</summary>
public sealed class SceneInputTests
{
    private static byte[] Cover(SKColor back, SKColor? front = null, int side = 200)
    {
        using var bitmap = new SKBitmap(side, side);
        bitmap.Erase(back);
        if (front is { } color)
        {
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(side / 4f, side / 4f, side / 2f, side / 2f, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Run(DeckScene scene, float seconds) { for (float t = 0; t < seconds; t += 0.1f) scene.Advance(0.1f); }

    // ── the processor ───────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0f, 0.5f)]
    [InlineData(1f, 2f)]
    [InlineData(7f, 2f)]
    [InlineData(float.NaN, 0.5f)]
    public void TheSpeed_FollowsTheLoad_Slowly(float load, float expected)
    {
        using var scene = DeckScene.Create(new DeckSceneModel { FollowsLoad = true }, seed: 1);
        scene.Load = load;
        scene.Advance(0.1f);
        Assert.InRange(scene.Pace, 0.9f, 1.1f);   // no jump
        Run(scene, 20);
        Assert.Equal(expected, scene.Pace, 2);

        scene.TryUpdate(new DeckSceneModel());
        Run(scene, 20);
        Assert.Equal(1f, scene.Pace, 2);
    }

    [Fact]
    public void ASceneThatFollowsNothing_IgnoresBoth()
    {
        using var scene = DeckScene.Create(new DeckSceneModel(), seed: 1);
        scene.Load = 1f;
        scene.SetCover(SKColors.Red);
        Run(scene, 5);
        Assert.Equal(1f, scene.Pace);
        Assert.Equal(DeckScene.DefaultColor(DeckSceneKind.Aurora), scene.CurrentColor);
    }

    // ── the cover ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheColour_FadesToTheCover_AndBack()
    {
        var own = SKColor.Parse("#102030");
        var cover = SKColor.Parse("#E02040");
        using var scene = DeckScene.Create(new DeckSceneModel { ColorHex = "#102030", FollowsCover = true }, seed: 1);
        Assert.Equal(own, scene.CurrentColor);

        scene.SetCover(cover);
        scene.Advance(0.1f);
        Assert.InRange(scene.CurrentColor.Red, own.Red + 1, cover.Red - 100);
        Run(scene, 10);
        Assert.Equal(cover, scene.CurrentColor);

        scene.TryUpdate(new DeckSceneModel { ColorHex = "#102030", FollowsCover = true, Speed = 200 });
        Assert.Equal(cover, scene.CurrentColor);   // a slider does not bring the own colour back for a moment

        scene.SetCover(null);
        Run(scene, 10);
        Assert.Equal(own, scene.CurrentColor);
    }

    [Fact]
    public void ANewScene_StartsInTheColourOfTheCover()
    {
        byte[]? sent = null;
        using var deck = new PanoramaDeck(jpeg => sent = jpeg, useTimer: false);
        deck.SetSceneInputs(null, new SKColor(255, 0, 0));
        deck.SetScene(new DeckSceneModel { Kind = DeckSceneKind.Waves, FollowsCover = true });

        using var picture = SKBitmap.Decode(sent);
        Assert.True(picture.Pixels.Sum(p => (long)p.Red) > 3 * picture.Pixels.Sum(p => (long)p.Blue));
    }

    [Fact]
    public void TheMainColour_IsTheStrongOne_AndBrightEnough()
    {
        var found = CoverColor.Of(Cover(new SKColor(20, 20, 24), new SKColor(110, 20, 45)))!.Value;
        found.ToHsv(out float hue, out _, out float value);
        Assert.InRange(hue, 330, 355);
        Assert.InRange(value, 84, 100);

        CoverColor.Of(Cover(new SKColor(150, 160, 170), SKColors.Orange))!.Value.ToHsv(out hue, out _, out _);
        Assert.InRange(hue, 30, 48);   // the dull background does not win
    }

    [Fact]
    public void AGreyCover_OrABrokenOne_HasNoColour()
    {
        Assert.Null(CoverColor.Of(Cover(SKColors.Black, SKColors.White)));
        Assert.Null(CoverColor.Of(new byte[] { 1, 2, 3 }));
        Assert.Null(CoverColor.Of(Array.Empty<byte>()));
        Assert.Null(CoverColor.Of(null!));
    }

    private sealed class FakePlayer : ICoverSource
    {
        public string? Track;
        public byte[]? Picture;
        public bool Broken;
        public int Reads, Closed;
        public string? CurrentTrack() => Broken ? throw new InvalidOperationException() : Track;
        public byte[]? ReadCover() { Reads++; return Picture; }
        public void Dispose() => Closed++;
    }

    [Fact]
    public void ACover_ThatComesLate_IsTaken_AndTheColourBeforeStaysUntilThen()
    {
        var player = new FakePlayer { Track = "a", Picture = Cover(SKColors.Red) };
        int changes = 0;
        using var service = new AlbumCoverColorService(() => player, useTimer: false) { IsEnabled = true };
        service.Changed += () => changes++;

        service.Tick();
        var red = service.Color;
        Assert.NotNull(red);

        player.Track = "b";
        player.Picture = null;
        service.Tick();
        Assert.Equal(red, service.Color);
        player.Picture = Cover(SKColors.Blue);
        service.Tick();
        Assert.True(service.Color!.Value.Blue > 200);
        Assert.Equal(2, changes);

        for (int i = 0; i < 10; i++) service.Tick();
        Assert.Equal(1 + AlbumCoverColorService.Reads, player.Reads);   // then the picture is left alone
    }

    [Fact]
    public void WithoutACover_OrWithNothingPlayed_ThereIsNoColour()
    {
        var player = new FakePlayer { Track = "a", Picture = Cover(SKColors.Red) };
        using var service = new AlbumCoverColorService(() => player, useTimer: false) { IsEnabled = true };
        service.Tick();

        (player.Track, player.Picture) = ("b", null);
        for (int i = 0; i < AlbumCoverColorService.Reads; i++) { Assert.NotNull(service.Color); service.Tick(); }
        Assert.Null(service.Color);

        (player.Track, player.Picture) = ("c", Cover(SKColors.Red));
        service.Tick();
        Assert.NotNull(service.Color);
        player.Track = null;
        service.Tick();
        Assert.Null(service.Color);
    }

    [Fact]
    public void APlayerThatFails_IsAskedAgain_AndTurnedOffItIsLetGo()
    {
        var player = new FakePlayer { Track = "a", Picture = Cover(SKColors.Red) };
        using var service = new AlbumCoverColorService(() => player, useTimer: false);
        service.Tick();
        Assert.Equal(0, player.Reads);   // off: nobody is asked

        service.IsEnabled = true;
        service.Tick();
        player.Broken = true;
        service.Tick();
        Assert.Null(service.Color);
        player.Broken = false;
        service.Tick();
        Assert.NotNull(service.Color);

        int closed = player.Closed;
        service.IsEnabled = false;
        Assert.Equal(closed + 1, player.Closed);
    }

    // ── presets ─────────────────────────────────────────────────────────────────────────────

    private sealed class NoSecrets : ISecretProtectionService
    {
        public bool IsProtected(string? value) => false;
        public string? Protect(string? plainText) => plainText;
        public string? Unprotect(string? cipherText) => cipherText;
    }

    [Fact]
    public void Presets_AreKept_ReplacedByName_AndRemoved()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_presets_" + Guid.NewGuid().ToString("N"));
        try
        {
            var profiles = new ProfileService(dir, new NoSecrets());
            var scene = new DeckSceneModel { Kind = DeckSceneKind.Rain, Speed = 60, FollowsLoad = true };
            Assert.True(profiles.SaveScenePreset("  Calm rain ", scene));
            scene.Speed = 999;   // the preset is a copy
            Assert.False(profiles.SaveScenePreset("   ", scene));

            profiles = new ProfileService(dir, new NoSecrets());
            var saved = Assert.Single(profiles.GetScenePresets());
            Assert.Equal(("Calm rain", DeckSceneKind.Rain, 60, true), (saved.Name, saved.Scene.Kind, saved.Scene.Speed, saved.Scene.FollowsLoad));

            Assert.True(profiles.SaveScenePreset("CALM RAIN", new DeckSceneModel { Kind = DeckSceneKind.Snow }));
            Assert.Equal(DeckSceneKind.Snow, Assert.Single(profiles.GetScenePresets()).Scene.Kind);

            for (int i = 1; i < ScenePreset.MaxCount; i++) Assert.True(profiles.SaveScenePreset($"p{i}", scene));
            Assert.False(profiles.SaveScenePreset("one too many", scene));
            Assert.True(profiles.SaveScenePreset("p1", scene));   // one that is there can still be replaced

            profiles.RemoveScenePreset("calm rain");
            Assert.Null(profiles.FindScenePreset("Calm rain"));
            Assert.Equal(ScenePreset.MaxCount - 1, profiles.GetScenePresets().Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void AListBrokenByHand_IsRead_AsFarAsItGoes()
    {
        Assert.Empty(ScenePreset.Valid(null));
        Assert.Equal("ok", Assert.Single(ScenePreset.Valid(new[] { null!, new ScenePreset { Name = " " }, new ScenePreset { Name = "x", Scene = null! }, new ScenePreset { Name = "ok" } })).Name);
    }
}
