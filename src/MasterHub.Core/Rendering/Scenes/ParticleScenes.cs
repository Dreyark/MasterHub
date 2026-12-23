using System;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering.Scenes;

/// <summary>A scene of many small things that move on their own. The usual number of them is scaled by the density.</summary>
internal abstract class ParticleScene : DeckScene
{
    protected struct Particle
    {
        public float X, Y, Depth, Phase, SpeedX, SpeedY;
    }

    private readonly int _usual;

    protected Particle[] Particles { get; private set; }

    protected ParticleScene(DeckSceneModel model, int width, int height, int seed, int usual) : base(model, width, height, seed)
    {
        _usual = usual;
        Particles = new Particle[Amount(usual)];
        for (int i = 0; i < Particles.Length; i++) Particles[i] = Spawn(anywhere: true);
    }

    protected override void OnUpdated()
    {
        int old = Particles.Length, wanted = Amount(_usual);
        if (wanted == old) return;
        var particles = Particles;
        Array.Resize(ref particles, wanted);
        for (int i = old; i < wanted; i++) particles[i] = Spawn(anywhere: true);
        Particles = particles;
    }

    /// <param name="anywhere">Somewhere on the panel (the start), otherwise where new ones come in.</param>
    protected abstract Particle Spawn(bool anywhere);
}

internal sealed class RainScene : ParticleScene
{
    public RainScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed, 70) { }

    protected override Particle Spawn(bool anywhere)
    {
        float depth = Next(0.35f, 1f);
        return new Particle { X = Next(0, Width + 40), Y = anywhere ? Next(-20, Height) : Next(-40, -10), Depth = depth, SpeedY = 260f * depth };
    }

    protected override void Move(float dt)
    {
        for (int i = 0; i < Particles.Length; i++)
        {
            ref var p = ref Particles[i];
            p.Y += p.SpeedY * dt;
            p.X -= p.SpeedY * dt * 0.16f;
            if (p.Y > Height + 24) p = Spawn(anywhere: false);
        }
    }

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, Shade(0.10f), Shade(0.26f));
        using var drop = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        foreach (var p in Particles)
        {
            drop.StrokeWidth = 1f + 1.4f * p.Depth;
            drop.Color = Color.WithAlpha((byte)(210 * p.Depth));
            float length = 9f + 13f * p.Depth;
            canvas.DrawLine(p.X, p.Y, p.X + length * 0.16f, p.Y - length, drop);
        }
    }
}

internal sealed class SnowScene : ParticleScene
{
    public SnowScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed, 60) { }

    protected override Particle Spawn(bool anywhere)
    {
        float depth = Next(0.3f, 1f);
        return new Particle { X = Next(0, Width), Y = anywhere ? Next(0, Height) : Next(-16, -4), Depth = depth, Phase = Next(0, 6.28f), SpeedY = 12f + 26f * depth };
    }

    protected override void Move(float dt)
    {
        for (int i = 0; i < Particles.Length; i++)
        {
            ref var p = ref Particles[i];
            p.Y += p.SpeedY * dt;
            p.X += MathF.Sin(Time * 0.9f + p.Phase) * 9f * p.Depth * dt;
            if (p.Y > Height + 6) p = Spawn(anywhere: false);
        }
    }

    protected override void Draw(SKCanvas canvas)
    {
        var night = new SKColor(0x1A, 0x2A, 0x48);
        FillVertical(canvas, Mix(SKColors.Black, night, 0.6f), Mix(night, Color, 0.18f));
        using var flake = new SKPaint { IsAntialias = true };
        foreach (var p in Particles)
        {
            flake.Color = Color.WithAlpha((byte)(90 + 150 * p.Depth));
            canvas.DrawCircle(p.X, p.Y, 1f + 2.6f * p.Depth, flake);
        }
    }
}

internal sealed class FirefliesScene : ParticleScene
{
    public FirefliesScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed, 16) { }

    protected override Particle Spawn(bool anywhere) => new()
    {
        X = Next(0, Width), Y = Next(0, Height), Depth = Next(0.5f, 1f), Phase = Next(0, 6.28f), SpeedX = Next(0.25f, 0.6f), SpeedY = Next(0.25f, 0.6f)
    };

    protected override void Move(float dt)
    {
        for (int i = 0; i < Particles.Length; i++)
        {
            ref var p = ref Particles[i];
            p.X = Wrap(p.X + MathF.Cos(Time * p.SpeedX + p.Phase) * 20f * dt, Width);
            p.Y = Wrap(p.Y + MathF.Sin(Time * p.SpeedY + p.Phase * 1.7f) * 16f * dt, Height);
        }
    }

    // out on one side, in on the other, with room for the glow
    private static float Wrap(float value, float size) => value < -20 ? size + 20 : value > size + 20 ? -20 : value;

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, new SKColor(0x04, 0x0A, 0x0C), Mix(new SKColor(0x08, 0x24, 0x18), Color, 0.06f));
        foreach (var p in Particles)
        {
            float light = 0.25f + 0.75f * (0.5f + 0.5f * MathF.Sin(Time * 1.3f + p.Phase * 3f));
            Glow(canvas, p.X, p.Y, 9f + 11f * p.Depth, Color, light * p.Depth);
        }
    }
}

internal sealed class EmbersScene : ParticleScene
{
    public EmbersScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed, 42) { }

    protected override Particle Spawn(bool anywhere) => new()
    {
        X = Next(0, Width), Y = anywhere ? Next(0, Height) : Height + Next(2, 14), Depth = Next(0.35f, 1f), Phase = Next(0, 6.28f), SpeedY = Next(24f, 58f)
    };

    protected override void Move(float dt)
    {
        for (int i = 0; i < Particles.Length; i++)
        {
            ref var p = ref Particles[i];
            p.Y -= p.SpeedY * dt;
            p.X += MathF.Sin(Time * 1.6f + p.Phase) * 14f * dt;
            if (p.Y < -6) p = Spawn(anywhere: false);
        }
    }

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, Shade(0.04f), Shade(0.42f + 0.05f * MathF.Sin(Time * 1.1f)));
        using var spark = new SKPaint { IsAntialias = true };
        foreach (var p in Particles)
        {
            float left = Math.Clamp(p.Y / Height, 0f, 1f);   // it cools down on its way up
            spark.Color = Mix(Color, SKColors.White, 0.35f * left).WithAlpha((byte)(235 * p.Depth * (0.25f + 0.75f * left)));
            canvas.DrawCircle(p.X, p.Y, 1.2f + 1.9f * p.Depth, spark);
        }
    }
}

internal sealed class StarsScene : ParticleScene
{
    public StarsScene(DeckSceneModel model, int width, int height, int seed) : base(model, width, height, seed, 90) { }

    protected override Particle Spawn(bool anywhere)
    {
        float depth = Next(0.2f, 1f);
        return new Particle { X = anywhere ? Next(0, Width) : Width + Next(1, 8), Y = Next(0, Height), Depth = depth, Phase = Next(0, 6.28f), SpeedX = 2f + 9f * depth };
    }

    protected override void Move(float dt)
    {
        for (int i = 0; i < Particles.Length; i++)
        {
            ref var p = ref Particles[i];
            p.X -= p.SpeedX * dt;
            if (p.X < -4) p = Spawn(anywhere: false);
        }
    }

    protected override void Draw(SKCanvas canvas)
    {
        FillVertical(canvas, SKColors.Black, Shade(0.16f));
        using var star = new SKPaint { IsAntialias = true };
        foreach (var p in Particles)
        {
            float twinkle = 0.65f + 0.35f * MathF.Sin(Time * 1.2f + p.Phase);
            star.Color = Color.WithAlpha((byte)(255 * p.Depth * twinkle));
            canvas.DrawCircle(p.X, p.Y, 0.7f + 1.3f * p.Depth, star);
        }
    }
}
