using System;
using System.Collections.Generic;
using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering.Scenes;

/// <summary>
/// The moving picture behind the keys (T-23). It knows nothing of the keypad: <see cref="Advance"/> moves it on in time, <see cref="DrawUnder"/>
/// paints the whole panel and <see cref="DrawOver"/> adds what lies on top of the keys (the rings of pressed keys).
/// Everything is slow and smooth on purpose, nothing in it can flash. Not safe for several threads: <see cref="PanoramaDeck"/> holds its lock.
/// </summary>
public abstract class DeckScene : IDisposable
{
    /// <summary>A longer pause (sleep, a busy PC) must not become a jump.</summary>
    public const float MaxStep = 0.25f;

    private const float RippleSeconds = 0.9f;
    private const int MaxRipples = 5;

    /// <summary>How slowly the scene follows the processor and a new cover: a jump of either is never seen as one.</summary>
    private const float PaceSeconds = 2f;
    private const float TintSeconds = 0.7f;

    private readonly List<(int Key, float X, float Y, float Age)> _ripples = new();
    private DeckSceneModel _model;
    private SKColor? _cover;
    private (float R, float G, float B) _color;

    protected DeckScene(DeckSceneModel model, int width, int height, int seed)
    {
        _model = model.Clone();
        Width = width;
        Height = height;
        Random = new Random(seed);
        SetColor(ColorOf(_model));
    }

    public DeckSceneKind Kind => _model.Kind;
    protected int Width { get; }
    protected int Height { get; }
    protected Random Random { get; }
    protected SKColor Color { get; private set; }

    /// <summary>Seconds of the scene's own time (the speed is already in it).</summary>
    protected float Time { get; private set; }

    /// <summary>How busy the processor is (0–1); <c>null</c> = not known. Only used when the scene follows it.</summary>
    public float? Load { get; set; }

    /// <summary>What the load makes of the speed: 1 = nothing.</summary>
    internal float Pace { get; private set; } = 1f;
    internal SKColor CurrentColor => Color;

    /// <summary>1 = the usual amount.</summary>
    protected float Density => DeckSceneModel.Percent(_model.Density) / 100f;

    /// <param name="seed">The same seed draws the same scene (tests and thumbnails).</param>
    public static DeckScene Create(DeckSceneModel model, bool portrait = false, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var (width, height) = ButtonImageRenderer.PanelViewSize(portrait);
        int s = seed ?? Environment.TickCount;
        return model.Kind switch
        {
            DeckSceneKind.Rain => new RainScene(model, width, height, s),
            DeckSceneKind.Snow => new SnowScene(model, width, height, s),
            DeckSceneKind.Fireflies => new FirefliesScene(model, width, height, s),
            DeckSceneKind.Embers => new EmbersScene(model, width, height, s),
            DeckSceneKind.Waves => new WavesScene(model, width, height, s),
            DeckSceneKind.Stars => new StarsScene(model, width, height, s),
            _ => new AuroraScene(model, width, height, s)
        };
    }

    /// <summary>The colour a scene has when none is chosen.</summary>
    public static SKColor DefaultColor(DeckSceneKind kind) => kind switch
    {
        DeckSceneKind.Rain => new SKColor(0x6F, 0xA8, 0xE8),
        DeckSceneKind.Snow => new SKColor(0xE6, 0xF0, 0xFF),
        DeckSceneKind.Fireflies => new SKColor(0xE8, 0xE0, 0x5A),
        DeckSceneKind.Embers => new SKColor(0xFF, 0x7A, 0x2E),
        DeckSceneKind.Waves => new SKColor(0x1F, 0xA8, 0xD8),
        DeckSceneKind.Stars => new SKColor(0xC8, 0xD4, 0xFF),
        _ => new SKColor(0x2E, 0xE0, 0xA0)
    };

    /// <summary>The colour the scene is drawn in; the lights that follow it get the same one.</summary>
    public static SKColor ColorOf(DeckSceneModel model) =>
        !string.IsNullOrWhiteSpace(model.ColorHex) && SKColor.TryParse(model.ColorHex, out var own) ? own.WithAlpha(255) : DefaultColor(model.Kind);

    /// <summary>The colour of a scene that may follow the cover of what is played.</summary>
    public static SKColor ColorOf(DeckSceneModel model, SKColor? cover) =>
        model.FollowsCover && cover is { } color ? color.WithAlpha(255) : ColorOf(model);

    /// <summary>The speed for a load of 0–1: half of the chosen one on an idle PC, twice on a busy one.</summary>
    internal static float PaceOf(float load) => 0.5f + 1.5f * Math.Clamp(float.IsFinite(load) ? load : 0f, 0f, 1f);

    /// <summary>The main colour of the cover of what is played, or <c>null</c>. The scene fades to it; <paramref name="atOnce"/> = it starts with it.</summary>
    public void SetCover(SKColor? color, bool atOnce = false)
    {
        _cover = color;
        if (atOnce) SetColor(ColorOf(_model, _cover));
    }

    /// <summary>Takes over colour, speed and amount without starting the scene again. <c>false</c>: another kind of scene, make a new one.</summary>
    public bool TryUpdate(DeckSceneModel model)
    {
        if (model.Kind != _model.Kind) return false;
        _model = model.Clone();
        if (!_model.FollowsCover || _cover == null) SetColor(ColorOf(_model));   // picked by hand: seen at once
        if (!_model.Ripples) _ripples.Clear();
        OnUpdated();
        return true;
    }

    public void Advance(float seconds)
    {
        float real = Math.Clamp(float.IsFinite(seconds) ? seconds : 0f, 0f, MaxStep);
        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            var r = _ripples[i];
            if (r.Age + real >= RippleSeconds) _ripples.RemoveAt(i);
            else _ripples[i] = r with { Age = r.Age + real };
        }

        float pace = _model.FollowsLoad && Load is { } load ? PaceOf(load) : 1f;
        Pace += (pace - Pace) * (1f - MathF.Exp(-real / PaceSeconds));
        FadeColor(ColorOf(_model, _cover), real);

        float dt = real * Math.Min(DeckSceneModel.Percent(_model.Speed) * Pace, DeckSceneModel.MaxPercent) / 100f;
        Time += dt;
        Move(dt);
    }

    private void SetColor(SKColor color)
    {
        _color = (color.Red, color.Green, color.Blue);
        Color = color;
    }

    private void FadeColor(SKColor target, float seconds)
    {
        if (Color == target) return;
        float t = 1f - MathF.Exp(-seconds / TintSeconds);
        _color = (_color.R + (target.Red - _color.R) * t, _color.G + (target.Green - _color.G) * t, _color.B + (target.Blue - _color.B) * t);
        bool there = Math.Abs(target.Red - _color.R) < 1f && Math.Abs(target.Green - _color.G) < 1f && Math.Abs(target.Blue - _color.B) < 1f;
        if (there) SetColor(target);
        else Color = new SKColor((byte)_color.R, (byte)_color.G, (byte)_color.B);
    }

    /// <summary>A key was pressed: a ring starts at its middle. A key that is hammered keeps the ring it has, so the deck never flickers.</summary>
    public void Press(int key, float x, float y)
    {
        if (!_model.Ripples || _ripples.Exists(r => r.Key == key && r.Age < RippleSeconds / 2)) return;
        if (_ripples.Count >= MaxRipples) _ripples.RemoveAt(0);
        _ripples.Add((key, x, y, 0f));
    }

    public void DrawUnder(SKCanvas canvas)
    {
        canvas.Clear(SKColors.Black);
        Draw(canvas);
    }

    public void DrawOver(SKCanvas canvas)
    {
        if (_ripples.Count == 0) return;
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
        foreach (var r in _ripples)
        {
            float t = r.Age / RippleSeconds;
            ring.StrokeWidth = 10f - 6f * t;
            ring.Color = Mix(Color, SKColors.White, 0.35f).WithAlpha((byte)(150 * (1f - t)));
            canvas.DrawCircle(r.X, r.Y, 26f + 150f * t, ring);
        }
    }

    /// <summary>Moves the scene on by <paramref name="dt"/> seconds of its own time.</summary>
    protected virtual void Move(float dt) { }

    protected abstract void Draw(SKCanvas canvas);

    /// <summary>Colour or amount changed.</summary>
    protected virtual void OnUpdated() { }

    protected float Next(float min, float max) => min + (float)Random.NextDouble() * (max - min);

    protected int Amount(int usual) => Math.Max(1, (int)MathF.Round(usual * Density));

    protected static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    /// <summary>The scene's colour, darker: for the backgrounds (under about #24 the LCD shows black).</summary>
    protected SKColor Shade(float brightness) => Mix(SKColors.Black, Color, brightness);

    protected void FillVertical(SKCanvas canvas, SKColor top, SKColor bottom)
    {
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Height), new[] { top, bottom }, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, Width, Height, paint);
    }

    /// <summary>A soft round light.</summary>
    protected static void Glow(SKCanvas canvas, float x, float y, float radius, SKColor color, float strength)
    {
        byte alpha = (byte)(255 * Math.Clamp(strength, 0f, 1f));
        if (alpha == 0) return;
        using var shader = SKShader.CreateRadialGradient(new SKPoint(x, y), radius,
            new[] { color.WithAlpha(alpha), color.WithAlpha((byte)(alpha / 4)), color.WithAlpha(0) }, new[] { 0f, 0.35f, 1f }, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Plus };
        canvas.DrawCircle(x, y, radius, paint);
    }

    public virtual void Dispose() => GC.SuppressFinalize(this);
}
