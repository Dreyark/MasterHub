using System;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering.Scenes;

/// <summary>Curtains of light: strips that sway, brightest at their lower edge.</summary>
internal sealed class AuroraScene : DeckScene
{
    /// <summary>The curtains are drawn this much smaller and stretched: that makes them soft, and cheap.</summary>
    private const int Shrink = 6;

    private readonly SKSurface _small;

    public AuroraScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed) =>
        _small = SKSurface.Create(new SKImageInfo(width / Shrink, height / Shrink, SKColorType.Rgba8888, SKAlphaType.Premul));

    public override void Dispose()
    {
        _small.Dispose();
        base.Dispose();
    }

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, new SKColor(0x05, 0x08, 0x16), Shade(0.14f));

        DrawCurtains(_small.Canvas);
        using var curtainsPicture = _small.Snapshot();
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus };
        canvas.DrawImage(curtainsPicture, new SKRect(0, 0, Width, Height), new SKSamplingOptions(SKFilterMode.Linear), add);
    }

    private void DrawCurtains(SKCanvas canvas)
    {
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        canvas.Scale(1f / Shrink);

        Color.ToHsl(out float h, out float s, out float l);
        int curtains = Math.Clamp(Amount(3), 1, 6);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Plus };
        for (int c = 0; c < curtains; c++)
        {
            // neighbours differ a little in hue, like the real thing
            var color = SKColor.FromHsl((h + c * 28f) % 360f, s, l);
            float reach = Height * (0.55f + 0.12f * MathF.Sin(Time * 0.21f + c * 2.1f));
            for (int x = 0; x < Width; x += Shrink)
            {
                float foot = Height * (0.52f + 0.09f * c) + Height * 0.16f * MathF.Sin(x * 0.013f + Time * 0.45f + c * 1.9f)
                             + Height * 0.06f * MathF.Sin(x * 0.041f - Time * 0.7f + c);
                float light = 0.5f + 0.5f * MathF.Sin(x * 0.027f + Time * 0.6f + c * 2.6f);
                byte alpha = (byte)(35 + 95 * light);

                using var shader = SKShader.CreateLinearGradient(new SKPoint(0, foot - reach), new SKPoint(0, foot + 18f),
                    new[] { color.WithAlpha(0), color.WithAlpha(alpha), color.WithAlpha(0) }, new[] { 0f, 0.86f, 1f }, SKShaderTileMode.Clamp);
                paint.Shader = shader;
                canvas.DrawRect(x, foot - reach, Shrink, reach + 18f, paint);
                paint.Shader = null;
            }
        }
        canvas.Restore();
    }
}

/// <summary>Water: layers of waves, the nearest one the brightest.</summary>
internal sealed class WavesScene : DeckScene
{
    public WavesScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed) { }

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, Shade(0.06f), Shade(0.22f));

        int layers = Math.Clamp(Amount(4), 2, 8);
        using var paint = new SKPaint { IsAntialias = true };
        for (int i = 0; i < layers; i++)
        {
            float near = (i + 1f) / layers;
            float level = Height * (0.22f + 0.66f * i / layers);
            float height = Height * (0.035f + 0.03f * near);
            float direction = i % 2 == 0 ? 1f : -0.7f;

            using var builder = new SKPathBuilder();
            builder.MoveTo(0, Height);
            for (int x = 0; x <= Width + 8; x += 8)
            {
                float y = level + height * MathF.Sin(x * 0.018f + Time * 0.8f * direction + i * 1.7f)
                                + height * 0.45f * MathF.Sin(x * 0.041f - Time * 0.55f + i * 0.9f);
                builder.LineTo(x, y);
            }
            builder.LineTo(Width + 8, Height);
            builder.Close();
            using var path = builder.Detach();

            paint.Color = Shade(0.25f + 0.6f * near).WithAlpha(150);
            canvas.DrawPath(path, paint);
        }
    }
}
