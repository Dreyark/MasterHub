using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>H-1: one place for the positions of the keys, and the test that shows on a real deck whether they are right.</summary>
public class KeyPositionTests
{
    private static Task NoDelay(TimeSpan time, CancellationToken ct) => Task.CompletedTask;

    [Fact]
    public void TheAppsPositions_AreTheEvenPitch_AlsoOnAnUprightDeck()
    {
        for (int key = 0; key < 15; key++)
        {
            Assert.Equal((key % 5 * 102, key / 5 * 100), KeyLayout.Current.Origin(key));
            Assert.Equal((key % 3 * 100, key / 3 * 102), KeyLayout.Current.Origin(key, portrait: true));
        }
        Assert.Equal((408, 200), KeyLayout.Current.Origin(99));
    }

    [Fact]
    public void EveryKey_LiesOnThePanel_InBothSets()
    {
        foreach (var layout in KeyPositionTest.Sets)
        {
            for (int key = 0; key < 15; key++)
            {
                var (x, y) = layout.Origin(key);
                Assert.InRange(x, 0, ButtonImageRenderer.PanelWidth - ButtonImageRenderer.ButtonWidth);
                Assert.InRange(y, 0, ButtonImageRenderer.PanelHeight - ButtonImageRenderer.ButtonHeight);
            }
        }
        Assert.Same(KeyLayout.Current, KeyPositionTest.Sets[0]);
    }

    [Fact]
    public void Wallpapers_AreCutAtTheSharedPositions()
    {
        using var picture = KeyPositionTest.DrawPicture();
        using var image = SKImage.FromBitmap(picture);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        byte[] panel = data.ToArray();
        var all = ButtonImageRenderer.SliceAllPanoramicKeyJpegs(panel);
        var expected = KeyPositionTest.CutKeys(picture, KeyLayout.Current);

        for (int key = 0; key < 15; key++)
        {
            Assert.True(Difference(expected[key], all[key]) < 6, $"key {key}");
            Assert.True(Difference(expected[key], ButtonImageRenderer.SlicePanoramicKeyJpeg(panel, key)) < 6, $"key {key} alone");
        }
        Assert.True(Difference(KeyPositionTest.CutKeys(picture, KeyLayout.Measured)[4], all[4]) > 15);
    }

    [Fact]
    public async Task OnAVirtualDeck_NothingMovesWithItsOwnPositions_AndTheOtherSetJumps()
    {
        using var deck = new VirtualDeck();
        deck.DiscoverAndConnect();
        var shots = new List<(KeyPositionStep Step, byte[] Picture)>();
        KeyPositionStep now = default;

        bool done = await KeyPositionTest.RunAsync(deck, step => now = step, delay: (_, _) =>
        {
            shots.Add((now, deck.Picture()!));
            return Task.CompletedTask;
        });

        Assert.True(done);
        Assert.Equal(KeyPositionTest.Rounds * 2 * KeyPositionTest.Sets.Length, shots.Count);
        Assert.False(deck.IsModuleHeld(MasterHubModuleType.KeyDeck15));
        byte[] Shot(int set, bool whole) => shots.Last(s => s.Step == new KeyPositionStep(set, whole)).Picture;
        double still = Difference(Shot(0, true), Shot(0, false)), jump = Difference(Shot(1, true), Shot(1, false));
        Assert.True(still < 3, $"moved by {still}");
        Assert.True(jump > 4 * still + 3, $"{jump} against {still}");
    }

    [Fact]
    public async Task AnUprightDeck_GetsTheSamePictures_NotTurned()
    {
        using var deck = new VirtualDeck();
        deck.DiscoverAndConnect();
        deck.Tilt(true);
        Assert.True(deck.HoldModule(MasterHubModuleType.KeyDeck15));
        Assert.Equal(-1, deck.ShowTestPicture(15, [1]));
        Assert.Equal(-1, deck.ShowTestPicture(0, []));
        deck.ReleaseModule(MasterHubModuleType.KeyDeck15);
        Assert.NotEqual(0, deck.ShowTestPicture(0, [1]));   // only while the module is held

        Assert.True(await KeyPositionTest.RunAsync(deck, delay: NoDelay));
        Assert.Equal(0, deck.Modules.Single(m => m.Type == MasterHubModuleType.KeyDeck15).BrokenPictures);
    }

    [Fact]
    public async Task WithoutKeys_OrWhenStopped_TheModuleIsGivenBack()
    {
        using var deck = new VirtualDeck();
        deck.DiscoverAndConnect();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => KeyPositionTest.RunAsync(deck, step => { if (!step.Whole) stop.Cancel(); }, stop.Token, NoDelay));
        Assert.False(deck.IsModuleHeld(MasterHubModuleType.KeyDeck15));

        deck.Attach(MasterHubModuleType.KeyDeck15, false);
        Assert.False(await KeyPositionTest.RunAsync(deck, delay: NoDelay));
    }

    /// <summary>The average difference of the brightness of two pictures, 0–255.</summary>
    private static double Difference(byte[] a, byte[] b)
    {
        using var first = SKBitmap.Decode(a);
        using var second = SKBitmap.Decode(b);
        Assert.Equal((first.Width, first.Height), (second.Width, second.Height));
        var (one, two) = (first.Pixels, second.Pixels);
        return one.Select((p, i) => Math.Abs(p.Green - two[i].Green)).Average();
    }
}
