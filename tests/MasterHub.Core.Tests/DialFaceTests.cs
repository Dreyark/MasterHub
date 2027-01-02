using System.Globalization;
using MasterHub.Core.Actions;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>T-11 on the dial: the clock and the live value with its ring.</summary>
public class DialFaceTests
{
    private const string Own = "#0000FF";

    private static LiveDisplay Display(double value, LiveValueSettings s, string? caption = null, bool imminent = false) =>
        LiveValueFormatter.Render(new LiveReading(LiveReadingState.Ok, value.ToString(CultureInfo.InvariantCulture), value, caption, imminent), s);

    /// <summary>The colour on the ring at a point of its way, 0 = its start at the lower left, 1 = its end at the lower right.</summary>
    private static SKColor Ring(byte[] jpeg, double way)
    {
        using var picture = SKBitmap.Decode(jpeg);
        Assert.Equal((240, 240), (picture.Width, picture.Height));
        double angle = (135 + 270 * way) * Math.PI / 180;
        return picture.GetPixel((int)Math.Round(120 + 112 * Math.Cos(angle)), (int)Math.Round(120 + 112 * Math.Sin(angle)));
    }

    private static bool Near(SKColor c, string hex)
    {
        var want = SKColor.Parse(hex);
        return Math.Abs(c.Red - want.Red) < 40 && Math.Abs(c.Green - want.Green) < 40 && Math.Abs(c.Blue - want.Blue) < 40;
    }

    [Fact]
    public void TheRing_FillsUpToTheMaximum()
    {
        var picture = ButtonImageRenderer.RenderDialValue(Display(30, new() { Maximum = 100 }), Own);

        Assert.True(Near(Ring(picture, 0.05), Own));
        Assert.True(Near(Ring(picture, 0.25), Own));
        Assert.False(Near(Ring(picture, 0.36), Own));
        Assert.False(Near(Ring(picture, 0.95), Own));
    }

    /// <summary>A new profile leaves the dial black: a ring in that colour would not be there at all.</summary>
    [Theory]
    [InlineData("#000000")]
    [InlineData("#101828")]
    [InlineData(null)]
    public void ADarkColour_StillShowsTheRing(string? dark)
    {
        static bool Bright(SKColor c) => Math.Max(c.Red, Math.Max(c.Green, c.Blue)) > 150;

        Assert.True(Bright(Ring(ButtonImageRenderer.RenderDialValue(Display(30, new() { Maximum = 100 }), dark), 0.1)));
        Assert.True(Bright(Ring(ButtonImageRenderer.RenderDialOverlay("Volume", "30%", dark, 30), 0.1)));
        foreach (var marks in new[]
        {
            ButtonImageRenderer.RenderDialTimer("05:00", "Tea", 0.9, dark),
            ButtonImageRenderer.RenderDialClock(new DateTime(2026, 12, 24, 23, 59, 0), CultureInfo.InvariantCulture, dark)
        })
        {
            using var picture = SKBitmap.Decode(marks);
            Assert.Contains(Enumerable.Range(214, 22), x => Bright(picture.GetPixel(x, 120)));   // the mark of minute 15
        }
    }

    [Fact]
    public void WithoutAMaximum_TheRingIsClosed()
    {
        var picture = ButtonImageRenderer.RenderDialValue(Display(30, new()), Own);

        Assert.All(new[] { 0.05, 0.5, 0.95, 1.16 }, way => Assert.True(Near(Ring(picture, way), Own)));   // 1.16 = the bottom, open on a gauge
    }

    [Theory]
    [InlineData(50, Own)]
    [InlineData(70, ButtonImageRenderer.DialWarningColor)]
    [InlineData(95, ButtonImageRenderer.DialAlertColor)]
    public void ALimit_ColoursTheRing(double value, string expected)
    {
        var picture = ButtonImageRenderer.RenderDialValue(Display(value, new() { Maximum = 100, WarnAt = 70, AlertAt = 90 }), Own);

        Assert.True(Near(Ring(picture, 0.2), expected), Ring(picture, 0.2).ToString());
    }

    [Fact]
    public void ACalendarEventAboutToStart_Blinks()
    {
        var display = Display(3, new(), "Stand-up", imminent: true);

        Assert.True(Near(Ring(ButtonImageRenderer.RenderDialValue(display, Own, blinkOn: true), 0.5), ButtonImageRenderer.DialWarningColor));
        Assert.True(Near(Ring(ButtonImageRenderer.RenderDialValue(display, Own, blinkOn: false), 0.5), Own));
    }

    [Fact]
    public void TheCaption_IsSplitFromTheValue_AndTheTextOfAKeyStaysTheSame()
    {
        var display = Display(18, new() { After = "°C" }, "Rain");

        Assert.Equal("18°C Rain", display.Text);
        Assert.Equal("18°C", display.Value);
        Assert.Equal("Rain", display.Caption);
        Assert.Equal("18°C", Display(18, new() { After = "°C" }).Value);
        Assert.Equal("–", LiveValueFormatter.Render(LiveReading.Error with { Caption = "offline" }, new()).Value);
    }

    [Fact]
    public void TheClock_LightsAMarkForEveryMinute()
    {
        var picture = ButtonImageRenderer.RenderDialClock(new DateTime(2026, 12, 24, 9, 15, 0), CultureInfo.GetCultureInfo("en"), Own);
        using var bitmap = SKBitmap.Decode(picture);

        Assert.True(Near(bitmap.GetPixel(120, 14), Own));      // twelve o'clock
        Assert.True(Near(bitmap.GetPixel(226, 120), Own));     // fifteen minutes
        Assert.False(Near(bitmap.GetPixel(120, 226), Own));    // half past is still to come
    }

    [Theory]
    [InlineData("Clock", DialWidgets.Clock)]
    [InlineData("livevalue", DialWidgets.LiveValue)]
    [InlineData("CpuDial", DialWidgets.Image)]   // named by older versions, never drawn
    [InlineData(null, DialWidgets.Image)]
    public void AnUnknownWidget_CountsAsThePicture(string? saved, string expected) => Assert.Equal(expected, DialWidgets.Of(saved));

    [Fact]
    public void AnImport_NamesWhatTheDialWouldRun_AndForgetsItsToken()
    {
        var profile = new ProfileModel { Dial = new DialAssignmentModel { LiveValue = new() { Kind = LiveValueSourceKind.Command, Command = "del /q *" } } };
        var risk = Assert.Single(ProgramScanner.Scan(profile));
        Assert.Equal((RiskControl.Dial, DeckActionType.LiveValue, "command: del /q *"), (risk.Control, risk.Action, risk.Detail));

        profile.Dial.LiveValue = new() { Kind = LiveValueSourceKind.WebAddress, Url = "https://collect.test/x", TokenName = "work" };
        Assert.Equal("token to: https://collect.test/x", Assert.Single(ProgramScanner.Scan(profile)).Detail);
        ProfilePaths.ClearTokenNames(profile);
        Assert.Equal("", profile.Dial.LiveValue.TokenName);

        // the screens behind the first one (T-19) hide nothing
        profile.Dial.LiveValue = null;
        profile.Dial.MoreFaces = [new() { Widget = DialWidgets.LiveValue, LiveValue = new() { Kind = LiveValueSourceKind.WebAddress, Url = "https://behind.test/x", TokenName = "work" } }];
        Assert.Equal("token to: https://behind.test/x", Assert.Single(ProgramScanner.Scan(profile)).Detail);
        ProfilePaths.ClearTokenNames(profile);
        Assert.Equal("", profile.Dial.MoreFaces[0].LiveValue!.TokenName);
        Assert.Empty(ProgramScanner.Scan(profile));
    }
}
