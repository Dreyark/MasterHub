using System;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Devices.Virtual;

/// <summary>Draws what a person sees on the virtual deck: the 15 windows of the key module, turned the way the deck stands, and the round dial.</summary>
internal static class VirtualDeckPicture
{
    private const int Margin = 20, DialSize = 240, KeySize = ButtonImageRenderer.ButtonWidth;
    private static readonly SKColor Housing = new(0x2A, 0x2A, 0x2E);
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear);

    public static byte[]? Draw((ScreenPart Screen, ScreenPart?[] Keys, byte Backlight)? keys, (ScreenPart Screen, ScreenPart?[] Keys, byte Backlight)? dial, int angle)
    {
        if (keys == null && dial == null) return null;
        var (panelWidth, panelHeight) = ButtonImageRenderer.PanelViewSize(KeyOrientationHelper.IsPortrait(angle));
        int width = Margin + (keys == null ? 0 : panelWidth + Margin) + (dial == null ? 0 : DialSize + Margin);
        int height = 2 * Margin + Math.Max(keys == null ? 0 : panelHeight, dial == null ? 0 : DialSize);

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(Housing);
        float x = Margin;
        if (keys is { } k)
        {
            canvas.Save();
            // the driver turns its pictures clockwise by the angle of the deck; the person looks at them turned back
            canvas.Translate(x + panelWidth / 2f, height / 2f);
            canvas.RotateDegrees(-angle);
            canvas.Translate(-ButtonImageRenderer.PanelWidth / 2f, -ButtonImageRenderer.PanelHeight / 2f);
            DrawKeys(canvas, k.Screen, k.Keys, k.Backlight);
            canvas.Restore();
            x += panelWidth + Margin;
        }
        if (dial is { } d)
        {
            var place = SKRect.Create(x, (height - DialSize) / 2f, DialSize, DialSize);
            using var circle = new SKPathBuilder();
            circle.AddOval(place);
            using var path = circle.Detach();
            canvas.Save();
            canvas.ClipPath(path, SKClipOperation.Intersect, true);
            DrawPart(canvas, d.Screen, place);
            Dim(canvas, place, d.Backlight);
            canvas.Restore();
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void DrawKeys(SKCanvas canvas, ScreenPart screen, ScreenPart?[] keys, byte backlight)
    {
        using var panel = screen.Jpeg == null ? null : SKBitmap.Decode(screen.Jpeg);
        for (int i = 0; i < keys.Length; i++)
        {
            var (x, y) = KeyLayout.Current.Origin(i);
            var window = SKRect.Create(x, y, KeySize, KeySize);
            canvas.Save();
            canvas.ClipRect(window);
            if (keys[i] is { } own) DrawPart(canvas, own, window);
            else if (panel != null) canvas.DrawBitmap(panel, SKRect.Create(ButtonImageRenderer.PanelWidth, ButtonImageRenderer.PanelHeight), Smooth, null);
            else DrawPart(canvas, screen, window);
            Dim(canvas, window, backlight);
            canvas.Restore();
        }
    }

    private static void DrawPart(SKCanvas canvas, ScreenPart part, SKRect place)
    {
        using var picture = part.Jpeg == null ? null : SKBitmap.Decode(part.Jpeg);
        if (picture != null)
        {
            canvas.DrawBitmap(picture, place, Smooth, null);
            return;
        }
        using var paint = new SKPaint { Color = new SKColor(part.R, part.G, part.B) };
        canvas.DrawRect(place, paint);
    }

    private static void Dim(SKCanvas canvas, SKRect place, byte backlight)
    {
        using var paint = new SKPaint { Color = SKColors.Black.WithAlpha((byte)((100 - Math.Min(backlight, (byte)100)) * 220 / 100)) };
        canvas.DrawRect(place, paint);
    }
}
