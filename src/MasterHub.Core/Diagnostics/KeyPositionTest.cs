using System;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Diagnostics;

/// <summary>One step of the position test: which set of positions, and whether the picture goes out whole or as 15 key pictures.</summary>
public readonly record struct KeyPositionStep(int Set, bool Whole);

/// <summary>
/// Shows whether the app knows where the keys lie on the panel. The same picture is sent by turns as one picture of the whole panel and as
/// 15 key pictures cut out of it. With the right positions nothing moves between the two; with wrong ones the lines jump. Two sets of positions
/// are shown one after the other: <see cref="KeyLayout.Current"/> and <see cref="KeyLayout.Measured"/>. Nothing is stored in the module.
/// </summary>
public static class KeyPositionTest
{
    public const int Rounds = 5;
    private const MasterHubModuleType Keys = MasterHubModuleType.KeyDeck15;
    public static readonly TimeSpan StepTime = TimeSpan.FromMilliseconds(900);

    public static KeyLayout[] Sets => [KeyLayout.Current, KeyLayout.Measured];

    /// <returns><c>false</c> when the keys could not be taken or went away (unplugged, standby).</returns>
    public static async Task<bool> RunAsync(IDiagnosticsHardware hardware, Action<KeyPositionStep>? onStep = null, CancellationToken ct = default,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        delay ??= static (time, token) => Task.Delay(time, token);

        using var picture = DrawPicture();
        byte[] whole = Encode(picture);
        try
        {
            for (int set = 0; set < Sets.Length; set++)
            {
                var keys = CutKeys(picture, Sets[set]);
                for (int round = 0; round < Rounds; round++)
                {
                    onStep?.Invoke(new KeyPositionStep(set, true));
                    if (!Send(hardware, -1, whole, ct)) return false;
                    await delay(StepTime, ct).ConfigureAwait(false);

                    onStep?.Invoke(new KeyPositionStep(set, false));
                    for (int key = 0; key < keys.Length; key++)
                        if (!Send(hardware, key, keys[key], ct)) return false;
                    await delay(StepTime, ct).ConfigureAwait(false);
                }
            }
            return true;
        }
        finally
        {
            hardware.ReleaseModule(Keys);
        }
    }

    private static bool Send(IDiagnosticsHardware hardware, int key, byte[] jpeg, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return hardware.HoldModule(Keys) && hardware.ShowTestPicture(key, jpeg) == 0;
    }

    /// <summary>
    /// Lines that run on from key to key: a fine grid for a shift of a pixel or two, and rings and diagonals whose direction shows which way
    /// the picture is off.
    /// </summary>
    internal static SKBitmap DrawPicture()
    {
        const int width = ButtonImageRenderer.PanelWidth, height = ButtonImageRenderer.PanelHeight;
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);

        using var grid = new SKPaint { Color = new SKColor(0x50, 0x50, 0x58), StrokeWidth = 2, IsStroke = true };
        for (int x = 0; x < width; x += 16) canvas.DrawLine(x, 0, x, height, grid);
        for (int y = 0; y < height; y += 16) canvas.DrawLine(0, y, width, y, grid);

        using var rings = new SKPaint { Color = new SKColor(0x00, 0xD0, 0xFF), StrokeWidth = 3, IsStroke = true, IsAntialias = true };
        for (int radius = 40; radius <= 280; radius += 40) canvas.DrawCircle(width / 2f, height / 2f, radius, rings);

        using var diagonals = new SKPaint { Color = new SKColor(0xFF, 0xB0, 0x20), StrokeWidth = 4, IsStroke = true, IsAntialias = true };
        for (int x = -height; x < width; x += 68) canvas.DrawLine(x, height, x + height, 0, diagonals);
        return bitmap;
    }

    internal static byte[][] CutKeys(SKBitmap picture, KeyLayout layout)
    {
        var keys = new byte[layout.Columns.Count * layout.Rows.Count][];
        for (int key = 0; key < keys.Length; key++)
        {
            var (x, y) = layout.Origin(key);
            using var cut = new SKBitmap(new SKImageInfo(ButtonImageRenderer.ButtonWidth, ButtonImageRenderer.ButtonHeight, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(cut)) canvas.DrawBitmap(picture, -x, -y, SKSamplingOptions.Default);
            keys[key] = Encode(cut);
        }
        return keys;
    }

    internal static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = JpegEncoding.Encode(image, 95);
        return data.ToArray();
    }
}
