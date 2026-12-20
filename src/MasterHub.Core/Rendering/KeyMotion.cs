using System;
using System.Collections.Generic;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// The frames of a moving key (T-21d), made from the key's finished picture, so every label, icon and style moves alike.
/// Slow and smooth on purpose: one loop takes three seconds, so nothing on the deck can flash.
/// </summary>
public static class KeyMotion
{
    public const int FramesPerSecond = 8;
    public const int FrameCount = 24;

    /// <summary>Every moving key sends up to 8 pictures a second; more than this many at once would hold up everything else.</summary>
    public const int MaxMovingKeys = 4;

    private const int ShineFrames = 8;

    /// <param name="stillJpeg">The key as it would be drawn without motion; frames where nothing moves are exactly these bytes.</param>
    /// <param name="startFrame">Where the loop begins: a key that is redrawn (a clock, a counter) carries on where it was.</param>
    public static IReadOnlyList<byte[]> Frames(byte[] stillJpeg, KeyMotionKind motion, string? colorHex, int startFrame = 0)
    {
        if (motion == KeyMotionKind.None) return new[] { stillJpeg };
        using var still = SKBitmap.Decode(stillJpeg);
        if (still == null) return new[] { stillJpeg };

        var color = SKColor.TryParse(colorHex, out var own) && Math.Max(own.Red, Math.Max(own.Green, own.Blue)) >= 0x60
            ? own
            : new SKColor(0x5E, 0x81, 0xF4);

        var frames = new byte[FrameCount][];
        for (int i = 0; i < FrameCount; i++)
        {
            int frame = ((startFrame + i) % FrameCount + FrameCount) % FrameCount;
            frames[i] = Frame(still, stillJpeg, motion, color, frame);
        }
        return frames;
    }

    private static byte[] Frame(SKBitmap still, byte[] stillJpeg, KeyMotionKind motion, SKColor color, int frame)
    {
        // 0 at the start of the loop, 1 half way through, smooth in between
        float wave = (1f - MathF.Cos(2f * MathF.PI * frame / FrameCount)) / 2f;
        bool rests = motion == KeyMotionKind.Shine ? frame >= ShineFrames : frame == 0;
        if (rests) return stillJpeg;

        using var surface = SKSurface.Create(new SKImageInfo(still.Width, still.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.DrawBitmap(still, SKRect.Create(still.Width, still.Height), new SKSamplingOptions(SKFilterMode.Nearest));
        var all = SKRect.Create(still.Width, still.Height);

        // a card with black corners: the light stays on the card and does not spill onto its margin
        var corner = still.GetPixel(0, 0);
        if (motion != KeyMotionKind.Pulse && corner.Red + corner.Green + corner.Blue < 24)
        {
            using var card = KeyFrame.Card(still.Width, still.Height, 1);
            canvas.ClipRoundRect(card.Shape, SKClipOperation.Intersect, true);
        }

        switch (motion)
        {
            case KeyMotionKind.Pulse:
            {
                using var shade = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(110 * wave)) };
                canvas.DrawRect(all, shade);
                break;
            }
            case KeyMotionKind.Shine:
            {
                // the band starts left of the key and leaves it on the right
                float x = -0.6f * still.Width + 2.2f * still.Width * frame / (ShineFrames - 1);
                float half = still.Width * 0.28f;
                using var shader = SKShader.CreateLinearGradient(new SKPoint(x - half, 0), new SKPoint(x + half, half),
                    new[] { new SKColor(255, 255, 255, 0), new SKColor(255, 255, 255, 0x66), new SKColor(255, 255, 255, 0) },
                    new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Decal);
                using var light = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Screen };
                canvas.DrawRect(all, light);
                break;
            }
            case KeyMotionKind.Glow:
            {
                using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4f);
                using var ring = new SKPaint
                {
                    Style = SKPaintStyle.Stroke, StrokeWidth = 7f, IsAntialias = true, MaskFilter = blur,
                    Color = color.WithAlpha((byte)(235 * wave))
                };
                var edge = all;
                edge.Inflate(-3f, -3f);
                canvas.DrawRoundRect(edge, 7f, 7f, ring);
                break;
            }
        }

        using var image = surface.Snapshot();
        using var data = JpegEncoding.Encode(image, 100);
        return data.ToArray();
    }
}
