using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>The frames of a moving key (T-21d): a slow, smooth loop made from the finished picture.</summary>
public sealed class KeyMotionTests
{
    private static byte[] Still() => ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.Hotkey, 1, "Key", "", "#3060C0", "#FFFFFF", null);

    private static double Brightness(byte[] jpeg)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        return bitmap.Pixels.Average(p => (p.Red + p.Green + p.Blue) / 3.0);
    }

    [Theory]
    [InlineData(KeyMotionKind.Pulse)]
    [InlineData(KeyMotionKind.Shine)]
    [InlineData(KeyMotionKind.Glow)]
    public void TheLoop_Moves_WithoutFlashing(KeyMotionKind motion)
    {
        var still = Still();
        var frames = KeyMotion.Frames(still, motion, "#3060C0");
        var light = frames.Select(Brightness).ToList();

        Assert.Equal(KeyMotion.FrameCount, frames.Count);
        Assert.Contains(frames, f => !f.SequenceEqual(still));
        Assert.True(KeyMotion.FrameCount / (double)KeyMotion.FramesPerSecond >= 2, "a loop is slow");
        for (int i = 0; i < light.Count; i++)
            Assert.InRange(Math.Abs(light[(i + 1) % light.Count] - light[i]), 0, 20);   // no jump from one frame to the next
    }

    [Theory]
    [InlineData(KeyMotionKind.Shine)]
    [InlineData(KeyMotionKind.Glow)]
    public void TheLight_StaysOnTheCard(KeyMotionKind motion)
    {
        foreach (var frame in KeyMotion.Frames(Still(), motion, "#FFFFFF"))
        {
            using var bitmap = SKBitmap.Decode(frame);
            var corner = bitmap.GetPixel(0, 0);
            Assert.True(corner.Red + corner.Green + corner.Blue < 36, $"light in the corner: {corner}");
        }
    }

    [Fact]
    public void RestingFrames_AreTheStillPicture_SoNothingIsSentAgain()
    {
        var still = Still();

        var shine = KeyMotion.Frames(still, KeyMotionKind.Shine, null);

        Assert.True(shine.Count(f => ReferenceEquals(f, still)) >= KeyMotion.FrameCount / 2);
    }

    [Fact]
    public void ARedrawnKey_CarriesOnWhereItWas()
    {
        var still = Still();
        var fromStart = KeyMotion.Frames(still, KeyMotionKind.Pulse, null);

        var fromSix = KeyMotion.Frames(still, KeyMotionKind.Pulse, null, startFrame: 6);

        Assert.Equal(fromStart[6], fromSix[0]);
        Assert.Equal(still, Assert.Single(KeyMotion.Frames(still, KeyMotionKind.None, null)));
    }
}
