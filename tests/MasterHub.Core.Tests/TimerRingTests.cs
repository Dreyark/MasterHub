using MasterHub.Core.Actions;
using MasterHub.Core.Rendering;
using MasterHub.Core.Timers;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>T-13: the line around a timer key that shows the time left.</summary>
public sealed class TimerRingTests
{
    private static readonly TimeSpan Zero = TimeSpan.Zero;

    [Fact]
    public void TheFraction_IsTheTimeLeft_InWholeSeconds()
    {
        var timer = new DeckTimer(TimerKind.Countdown, new TimerSettings { TotalSeconds = 10 });
        Assert.Equal(1, timer.Snapshot(Zero).Fraction);
        timer.Apply(TimerCommand.StartPause, Zero);
        Assert.Equal(0.8, timer.Snapshot(TimeSpan.FromSeconds(2.4)).Fraction, 3);
        timer.Apply(TimerCommand.AddMinute, TimeSpan.FromSeconds(2.4));
        Assert.Equal(1, timer.Snapshot(TimeSpan.FromSeconds(2.4)).Fraction);   // more than the full time is still a full ring

        var watch = new DeckTimer(TimerKind.Stopwatch, new TimerSettings());
        watch.Apply(TimerCommand.StartPause, Zero);
        Assert.Equal(0.25, watch.Snapshot(TimeSpan.FromSeconds(75.9)).Fraction, 3);
    }

    [Fact]
    public void TheRing_IsLitClockwiseFromTheTop()
    {
        byte[] key = ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.TimerCountdown, 1, "TIMER", "03:20", "#101014", "#FFFFFF", null);
        using var half = SKBitmap.Decode(ButtonImageRenderer.WithTimerRing(key, 0.5, "#FFFFFF"));
        Assert.Equal((72, 72), (half.Width, half.Height));

        // the line runs 2 … 5 px from the edge
        Assert.True(half.GetPixel(68, 36).Red > 180, "right side lit");
        Assert.InRange((int)half.GetPixel(3, 36).Red, 40, 130);   // left side: only the faint line
        using var none = SKBitmap.Decode(ButtonImageRenderer.WithTimerRing(key, 0, "#FFFFFF"));
        Assert.True(none.GetPixel(68, 36).Red < 130);
        using var full = SKBitmap.Decode(ButtonImageRenderer.WithTimerRing(key, 1, "#FFFFFF"));
        Assert.True(full.GetPixel(3, 36).Red > 180);
    }

    [Fact]
    public void ATransparentPicture_StaysTransparent_AndRubbishIsLeftAlone()
    {
        byte[] overlay = ButtonImageRenderer.RenderOverlayPng(() => ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.TimerCountdown, 1, "TIMER", "03:20", "#101014", "#FFFFFF", null));
        using var ring = SKBitmap.Decode(ButtonImageRenderer.WithTimerRing(overlay, 1, "#00FF00"));
        Assert.Equal(0, ring.GetPixel(12, 12).Alpha);
        Assert.True(ring.GetPixel(68, 36).Alpha > 180);

        byte[] rubbish = { 1, 2, 3 };
        Assert.Same(rubbish, ButtonImageRenderer.WithTimerRing(rubbish, 1, null));
    }

    /// <summary>A sheet to look at (only when MH_SHOTS is set).</summary>
    [Fact]
    public void Sheet()
    {
        if (Environment.GetEnvironmentVariable("MH_SHOTS") is not { Length: > 0 } folder) return;
        using var surface = SKSurface.Create(new SKImageInfo(5 * 76 * 3, 76 * 3));
        surface.Canvas.Scale(3);
        (string Title, string Time, string Back, double Part)[] keys = { ("TIMER", "05:00", "#101014", 1), ("TIMER", "03:20", "#101014", 0.66), ("WORK 2/4", "24:59", "#9A3412", 0.4), ("BREAK", "00:12", "#166534", 0.04), ("STOPWATCH", "1:12:45", "#F2F2F2", 0.75) };
        for (int i = 0; i < keys.Length; i++)
        {
            string text = keys[i].Back == "#F2F2F2" ? "#101014" : "#FFFFFF";
            byte[] key = ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.TimerCountdown, i + 1, keys[i].Title, keys[i].Time, keys[i].Back, text, null, leavesRoomForRing: true);
            using var bitmap = SKBitmap.Decode(ButtonImageRenderer.WithTimerRing(key, keys[i].Part, text));
            surface.Canvas.DrawBitmap(bitmap, new SKRect(i * 76 + 2, 2, i * 76 + 74, 74), new SKSamplingOptions(SKFilterMode.Nearest), null);
        }
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "timer_ring_sheet.png"), data.ToArray());
    }

    [Fact]
    public void TheClockFace_ShowsTheTimeLeft_AsASliceFromTwelveOClock()
    {
        byte[] key = ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.TimerCountdown, 1, "", "03:20", "#101014", "#FFFFFF", null);
        using var quarter = SKBitmap.Decode(ButtonImageRenderer.WithTimerClock(key, 0.25, "#FFFFFF"));
        Assert.Equal((72, 72), (quarter.Width, quarter.Height));
        Assert.True(quarter.GetPixel(44, 21).Red > 80, "upper right: left");
        Assert.True(quarter.GetPixel(28, 37).Red < 50, "lower left: gone");

        byte[] overlay = ButtonImageRenderer.RenderOverlayPng(() => ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.TimerCountdown, 1, "", "03:20", "#101014", "#FFFFFF", null));
        using var onWallpaper = SKBitmap.Decode(ButtonImageRenderer.WithTimerClock(overlay, 0.25, "#FFFFFF"));
        Assert.Equal(0, onWallpaper.GetPixel(28, 37).Alpha);

        byte[] rubbish = { 1, 2, 3 };
        Assert.Same(rubbish, ButtonImageRenderer.WithTimerClock(rubbish, 1, null));
    }

    [Fact]
    public void TheDial_LightsTheMarksOfTheTimeLeft()
    {
        using var half = SKBitmap.Decode(ButtonImageRenderer.RenderDialTimer("01:00", "WORK", 0.5, "#00FF00"));
        Assert.Equal((ButtonImageRenderer.DialWidth, ButtonImageRenderer.DialHeight), (half.Width, half.Height));
        Assert.True(half.GetPixel(225, 120).Green > 180);
        Assert.True(half.GetPixel(15, 120).Green < 90);
    }
}
