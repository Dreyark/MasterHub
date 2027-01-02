using System;
using System.Globalization;
using MasterHub.Core.LiveValues;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>What the dial can show besides its picture and a running timer: the time of day, or one live value with a ring (T-11).</summary>
public static partial class ButtonImageRenderer
{
    /// <summary>Colours of the ring once a limit is reached: bright, because they stand on black.</summary>
    public const string DialWarningColor = "#F97316";
    public const string DialAlertColor = "#FF5A4F";

    /// <summary>The time in the middle of sixty marks, lit up to the current minute, with the date under it.</summary>
    public static byte[] RenderDialClock(DateTime now, CultureInfo culture, string? colorHex)
    {
        using var surface = SKSurface.Create(new SKImageInfo(DialWidth, DialHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        var accent = AccentOnBlack(colorHex);
        var centre = new SKPoint(DialWidth / 2f, DialHeight / 2f);
        DrawClockMarks(canvas, centre, DialWidth / 2f - 8f, 60, 14f, 4f, i => i <= now.Minute ? accent : DialTrackColor);

        DrawFitted(canvas, now.ToString("HH:mm", CultureInfo.InvariantCulture), SKColors.White, new SKRect(centre.X - 80, 78, centre.X + 80, 146), 54, 30, maxLines: 1);
        DrawFitted(canvas, now.ToString("ddd " + culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture), accent, new SKRect(centre.X - 65, 146, centre.X + 65, 174), 20, 13, maxLines: 1);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }

    /// <summary>
    /// One value with a ring: filled up to the value's part of its maximum, or closed when no maximum is set. The ring takes the colour of
    /// the limit that was reached, otherwise <paramref name="colorHex"/>.
    /// </summary>
    /// <param name="blinkOn">The bright half of a blink (<see cref="LiveDisplay.Blink"/>): the ring stands in the warning colour.</param>
    /// <param name="ownCaption">What the user called the value (<see cref="LiveValueSettings.Caption"/>).</param>
    public static byte[] RenderDialValue(LiveDisplay display, string? colorHex, bool blinkOn = false, string ownCaption = "")
    {
        var (value, caption) = display.OnDial(ownCaption);
        using var surface = SKSurface.Create(new SKImageInfo(DialWidth, DialHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        string? ring = display.Severity switch
        {
            LiveSeverity.Alert => DialAlertColor,
            LiveSeverity.Warning => DialWarningColor,
            _ when display.Blink && blinkOn => DialWarningColor,
            _ => colorHex
        };
        var accent = AccentOnBlack(ring);
        DrawDialRing(canvas, accent, display.Percent is { } part ? (int)Math.Round(part * 100) : null);

        float centre = DialWidth / 2f;
        bool captioned = caption != null;
        DrawFitted(canvas, value, SKColors.White, new SKRect(centre - 80, captioned ? 66 : 80, centre + 80, captioned ? 130 : 160), 54, 20, maxLines: captioned ? 1 : 2);
        if (captioned) DrawFitted(canvas, caption!, accent, new SKRect(centre - 68, 132, centre + 68, 180), 20, 14, maxLines: 2);

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }
}
