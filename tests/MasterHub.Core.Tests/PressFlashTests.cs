using MasterHub.Core.Devices;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>T-34 #18: the short colour on a pressed key, and above all that the picture of the key always comes back.</summary>
public sealed class PressFlashTests : IDisposable
{
    private readonly FakeDeck _deck = new();
    private readonly Queue<TaskCompletionSource> _open = new();

    public PressFlashTests()
    {
        _deck.Only(_deck.Keys);
        _deck.DiscoverAndConnect();
        _deck.Flash = () =>
        {
            var wait = new TaskCompletionSource();
            _open.Enqueue(wait);
            return wait.Task;
        };
        Pipe.Clear();
    }

    public void Dispose() => _deck.Unplug();

    private PipeModule Pipe => _deck.Keys.Current;

    private static byte[] Picture(SKColor colour, int width = 72, int height = 72)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(colour);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>What went out since the last call: "colour 3", "key 3", "panel" (the first chunk of each picture).</summary>
    private List<string> Sent()
    {
        var features = Pipe.Features.Where(r => r[0] == 0x03 && r[1] == 0x37).Select(r => $"colour {r[2]}").ToList();
        // the pipe hands the pictures over in order, on its own thread: once this last report is there, everything before it is
        if (Pipe.Handle.AdjustLedSpeed(1) == 0)
            Assert.True(SpinWait.SpinUntil(() => Pipe.Writes.Any(r => r.Length != ReportBuilders.PictureReportLength), 10_000));
        var pictures = Pipe.Writes.Where(r => r.Length == ReportBuilders.PictureReportLength && r[2] == 0 && r[3] == 0)
            .Select(r => r[1] == ReportBuilders.OpcodePanoramaPicture ? "panel" : $"key {r[6]}").ToList();
        Pipe.Clear();
        return [.. features, .. pictures];
    }

    [Fact]
    public async Task ThePictureOfTheKey_ComesBack()
    {
        _deck.SetKeyImage(3, Picture(SKColors.Red));
        Assert.Equal(new[] { "key 3" }, Sent());

        var flash = _deck.FlashKeyAsync(3, 10, 20, 30);
        Assert.Equal(new[] { "colour 3" }, Sent());
        _open.Dequeue().SetResult();
        await flash;

        Assert.Equal(new[] { "key 3" }, Sent());
        _deck.SetKeyImage(3, Picture(SKColors.Red));   // it is known again: nothing to send
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task ANewPictureDuringTheColour_StaysAndIsNotSentTwice()
    {
        _deck.SetKeyImage(3, Picture(SKColors.Red));
        var flash = _deck.FlashKeyAsync(3, 10, 20, 30);
        Sent();

        _deck.SetKeyImage(3, Picture(SKColors.Red));   // the same one: the key shows a colour, so it has to go out
        Assert.Equal(new[] { "key 3" }, Sent());
        _open.Dequeue().SetResult();
        await flash;
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task PressedTwiceQuickly_TheLastColourIsTheOneThatEnds()
    {
        _deck.SetKeyImage(3, Picture(SKColors.Red));
        var first = _deck.FlashKeyAsync(3, 1, 1, 1);
        var second = _deck.FlashKeyAsync(3, 2, 2, 2);
        Sent();

        _open.Dequeue().SetResult();
        await first;
        Assert.Empty(Sent());
        _open.Dequeue().SetResult();
        await second;
        Assert.Equal(new[] { "key 3" }, Sent());
    }

    [Fact]
    public async Task OverAWallpaper_ThePanelComesBack_WithThePicturesThatLieOnIt()
    {
        _deck.SetPanoramicWallpaper(Picture(SKColors.Navy, 480, 272));
        _deck.SetKeyImage(7, Picture(SKColors.Red));   // a message on the wallpaper
        Sent();

        var flash = _deck.FlashKeyAsync(3, 1, 1, 1);
        _open.Dequeue().SetResult();
        await flash;
        Assert.Equal(new[] { "colour 3", "key 7", "panel" }, Sent().Order());

        flash = _deck.FlashKeyAsync(7, 1, 1, 1);
        _open.Dequeue().SetResult();
        await flash;
        Assert.Equal(new[] { "colour 7", "key 7" }, Sent());
    }

    [Fact]
    public async Task AWallpaperFrameDuringTheColour_IsEnough()
    {
        _deck.SetPanoramicWallpaper(Picture(SKColors.Navy, 480, 272));
        var flash = _deck.FlashKeyAsync(3, 1, 1, 1);
        _deck.SetPanoramicWallpaper(Picture(SKColors.Blue, 480, 272));
        Sent();
        _open.Dequeue().SetResult();
        await flash;
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task WhatCannotBePutBack_IsNotCovered()
    {
        await _deck.FlashKeyAsync(3, 1, 1, 1);    // nothing was drawn yet
        await _deck.FlashKeyAsync(15, 1, 1, 1);
        await _deck.FlashKeyAsync(-1, 1, 1, 1);

        _deck.SetKeyImage(3, Picture(SKColors.Red));
        Sent();
        Assert.True(_deck.HoldModule(MasterHubModuleType.KeyDeck15));   // the module test has the keys
        await _deck.FlashKeyAsync(3, 1, 1, 1);
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task ADeckThatFellAsleepMeanwhile_StaysDark()
    {
        _deck.SetKeyImage(3, Picture(SKColors.Red));
        var flash = _deck.FlashKeyAsync(3, 1, 1, 1);
        _deck.EnterStandby();
        Sent();
        _open.Dequeue().SetResult();
        await flash;
        Assert.Empty(Sent());

        await _deck.FlashKeyAsync(3, 1, 1, 1);
        Assert.Empty(Sent());
    }

    [Fact]
    public async Task OnATurnedDeck_TheSameKeyIsMeant()
    {
        _deck.RotationMode = DeckRotationMode.Manual180;
        _deck.SetKeyImage(0, Picture(SKColors.Red));
        Sent();
        var flash = _deck.FlashKeyAsync(0, 1, 1, 1);
        _open.Dequeue().SetResult();
        await flash;
        Assert.Equal(new[] { "colour 14", "key 14" }, Sent());
    }
}
