using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering.Scenes;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// The wallpaper of the whole keypad, as one picture (a still image, a GIF, a video or a living scene, T-23) with what the keys add on top of it: their text and icons.
/// It lays the overlays over the wallpaper, sends the result to the keypad as <b>one</b> 480 × 272 picture and hands each key its own 72 × 72 piece
/// (for the on-screen preview). Because the keys' text is part of the sent picture, a key with a label no longer cuts a hole in the wallpaper,
/// and a moving wallpaper keeps the labels on it.
/// Everything here is laid out as the user sees the deck: an upright deck is a 272 × 480 picture of 3 × 5 keys. The driver turns the finished
/// picture for the panel, the same way as it turns the picture of a single key.
/// </summary>
public sealed class PanoramaDeck : IDisposable
{
    public const int Keys = 15;

    private readonly Action<byte[]> _sendPanel;
    private readonly Action<int, byte[]>? _keyPreview;
    private readonly bool _useTimer;
    private readonly object _lock = new();
    private readonly byte[]?[] _overlayPng = new byte[Keys][];
    private readonly SKBitmap?[] _overlay = new SKBitmap?[Keys];
    private readonly Func<bool>? _isWatched;
    private readonly Func<bool>? _wantsPreview;
    private readonly Stopwatch _sinceStep = new();
    private IReadOnlyList<byte[]> _frames = Array.Empty<byte[]>();
    private DeckScene? _scene;
    private volatile SceneInputs _inputs = new(null, null);
    private readonly ConcurrentQueue<int> _presses = new();
    private int _frame;
    private bool _portrait;
    private int _intervalMs = 100;
    private Timer? _timer;
    private Timer? _refreshTimer;
    private bool _paused;
    private bool _disposed;

    /// <param name="sendPanel">Receives the finished 480 × 272 JPEG for the keypad.</param>
    /// <param name="keyPreview">Receives <c>(key, 72 × 72 JPEG)</c> for each key of every picture composed (the on-screen preview). Optional.</param>
    /// <param name="useTimer">Tests turn the timers off and call <see cref="Tick"/> and <see cref="Refresh"/> themselves.</param>
    /// <param name="isWatched">Asked before every step of a scene: nobody sees the deck (no keypad, the window in the tray), so nothing is drawn.</param>
    /// <param name="wantsPreview">Asked before the pieces for the screen are made: with the window hidden they are not.</param>
    public PanoramaDeck(Action<byte[]> sendPanel, Action<int, byte[]>? keyPreview = null, bool useTimer = true,
        Func<bool>? isWatched = null, Func<bool>? wantsPreview = null)
    {
        _isWatched = isWatched;
        _wantsPreview = wantsPreview;
        _sendPanel = sendPanel ?? throw new ArgumentNullException(nameof(sendPanel));
        _keyPreview = keyPreview;
        _useTimer = useTimer;
    }

    public bool HasSource
    {
        get { lock (_lock) return _scene != null || _frames.Count > 0; }
    }

    public bool IsAnimated
    {
        get { lock (_lock) return _scene != null || _frames.Count > 1; }
    }

    public int CurrentFrame
    {
        get { lock (_lock) return _frame; }
    }

    /// <summary>Where the top left corner of a key lies in the 480 × 272 picture (272 × 480 on an upright deck).</summary>
    public static (int X, int Y) KeyOrigin(int key, bool portrait = false) => KeyLayout.Current.Origin(key, portrait);

    /// <summary>Sets the wallpaper (480 × 272 JPEG frames, 272 × 480 when <paramref name="portrait"/>). One frame = a still picture; more = it
    /// plays, looping, at <paramref name="fps"/>.</summary>
    public void SetSource(IReadOnlyList<byte[]> frames, int fps = 10, bool portrait = false)
    {
        lock (_lock)
        {
            if (_disposed) return;

            _timer?.Dispose();
            _timer = null;
            DropScene();
            _frames = frames ?? Array.Empty<byte[]>();
            _frame = 0;
            _portrait = portrait;
            _intervalMs = 1000 / Math.Clamp(fps, 1, 30);

            if (_frames.Count > 1 && _useTimer && !_paused) _timer = new Timer(_ => Tick(), null, _intervalMs, _intervalMs);
        }

        Refresh();
    }

    /// <summary>
    /// Shows a living scene (T-23) behind the keys. The same kind of scene in the same orientation only takes over the new colour, speed and
    /// amount and carries on.
    /// </summary>
    public void SetScene(DeckSceneModel model, int fps = 10, bool portrait = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        bool isNew = false;
        lock (_lock)
        {
            if (_disposed) return;
            if (_scene == null || _portrait != portrait || !_scene.TryUpdate(model))
            {
                isNew = true;
                _timer?.Dispose();
                _timer = null;
                DropScene();
                _frames = Array.Empty<byte[]>();
                _frame = 0;
                _portrait = portrait;
                _scene = DeckScene.Create(model, portrait);
                TakeInputs(_scene, atOnce: true);
            }

            _intervalMs = 1000 / Math.Clamp(fps, 1, 30);
            if (_timer == null && _useTimer && !_paused)
            {
                _sinceStep.Restart();
                _timer = new Timer(_ => Tick(), null, _intervalMs, _intervalMs);
            }
        }

        if (isNew) Refresh();   // a new colour or speed is seen with the next step
    }

    /// <summary>What a scene may follow; it uses only what its settings ask for.</summary>
    /// <param name="Load">How busy the processor is, 0–1.</param>
    /// <param name="Cover">The main colour of the cover of what is played.</param>
    private sealed record SceneInputs(float? Load, SKColor? Cover);

    /// <summary>New values for a scene to follow; seen with its next step. Never waits for a picture on its way to the deck.</summary>
    public void SetSceneInputs(float? load, SKColor? cover) => _inputs = new SceneInputs(load, cover);

    // call with the lock held
    private void TakeInputs(DeckScene scene, bool atOnce = false)
    {
        var inputs = _inputs;
        scene.Load = inputs.Load;
        scene.SetCover(inputs.Cover, atOnce);
    }

    /// <summary>A key went down: the scene answers with a ring around it. Never waits for a picture on its way to the deck.</summary>
    public void Press(int key)
    {
        if ((uint)key < Keys && _presses.Count < Keys) _presses.Enqueue(key);
    }

    // call with the lock held
    private void TakePresses(DeckScene scene)
    {
        while (_presses.TryDequeue(out int key))
        {
            var (x, y) = KeyOrigin(key, _portrait);
            scene.Press(key, x + ButtonImageRenderer.ButtonWidth / 2f, y + ButtonImageRenderer.ButtonHeight / 2f);
        }
    }

    // call with the lock held
    private void DropScene()
    {
        _scene?.Dispose();
        _scene = null;
        _presses.Clear();
    }

    /// <summary>What a key adds on top of the wallpaper (a transparent 72 × 72 PNG), or <c>null</c> for nothing. Takes effect with the next picture.</summary>
    public void SetOverlay(int key, byte[]? png)
    {
        if ((uint)key >= Keys) return;

        lock (_lock)
        {
            if (_disposed) return;
            if (ReferenceEquals(_overlayPng[key], png)) return;

            _overlayPng[key] = png;
            _overlay[key]?.Dispose();
            _overlay[key] = null;
        }

        ScheduleRefresh();
    }

    /// <summary>Plays or pauses a moving wallpaper (standby, a locked PC) without losing the place.</summary>
    public void SetPaused(bool paused)
    {
        lock (_lock)
        {
            if (_disposed || _paused == paused) return;
            _paused = paused;
            if (_timer == null)
            {
                // it was started while the deck slept
                if (!paused && _useTimer && (_scene != null || _frames.Count > 1)) _timer = new Timer(_ => Tick(), null, _intervalMs, _intervalMs);
                return;
            }
            _timer.Change(paused ? Timeout.Infinite : _intervalMs, paused ? Timeout.Infinite : _intervalMs);
        }
    }

    /// <summary>Removes the wallpaper and stops playing. The keys go back to their own pictures.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            _refreshTimer?.Dispose();
            _refreshTimer = null;
            DropScene();
            _frames = Array.Empty<byte[]>();
            _frame = 0;
        }
    }

    /// <summary>One step of a moving wallpaper: the next frame is composed and sent.</summary>
    public void Tick()
    {
        // the step before is still on its way to a slow deck: this one is left out, otherwise they would queue up
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            if (_disposed || _paused) return;
            if (_scene != null)
            {
                if (_isWatched?.Invoke() == false) return;
                float seconds = _useTimer ? (float)_sinceStep.Elapsed.TotalSeconds : _intervalMs / 1000f;
                _sinceStep.Restart();
                TakeInputs(_scene);
                _scene.Advance(seconds);
                TakePresses(_scene);
            }
            else
            {
                if (_frames.Count <= 1) return;
                _frame = (_frame + 1) % _frames.Count;
            }
            ComposeAndSend();
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>Composes the current frame with the overlays and sends it now.</summary>
    public void Refresh()
    {
        lock (_lock)
        {
            if (_disposed || (_scene == null && _frames.Count == 0)) return;
            ComposeAndSend();
        }
    }

    // Many overlays arrive together (a profile with 15 keys): one picture for all of them, not fifteen.
    private void ScheduleRefresh()
    {
        if (!_useTimer) return;

        lock (_lock)
        {
            if (_disposed || _scene != null || _frames.Count == 0) return;   // a scene draws them with its next step
            _refreshTimer?.Dispose();
            _refreshTimer = new Timer(_ => Refresh(), null, 40, Timeout.Infinite);
        }
    }

    /// <summary>The picture that would be sent for the current frame, without sending it (tests).</summary>
    internal byte[]? ComposeCurrent()
    {
        lock (_lock)
        {
            if (_scene == null && _frames.Count == 0) return null;
            using var panel = Compose();
            return panel == null ? null : Encode(panel, 92);
        }
    }

    private void ComposeAndSend()
    {
        using var panel = Compose();
        if (panel == null) return;

        byte[] jpeg = Encode(panel, 92);
        try { _sendPanel(jpeg); } catch { /* a failed send must not stop a moving wallpaper */ }

        if (_keyPreview == null || _wantsPreview?.Invoke() == false) return;
        for (int key = 0; key < Keys; key++)
        {
            var (x, y) = KeyOrigin(key, _portrait);
            using var piece = new SKBitmap(ButtonImageRenderer.ButtonWidth, ButtonImageRenderer.ButtonHeight);
            if (!panel.ExtractSubset(piece, new SKRectI(x, y, x + ButtonImageRenderer.ButtonWidth, y + ButtonImageRenderer.ButtonHeight))) continue;

            try { _keyPreview(key, Encode(piece, 95)); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
    }

    /// <summary>The wallpaper frame with every overlay on top, as the user sees the deck. Call with the lock held.</summary>
    private SKBitmap? Compose()
    {
        if (_scene != null) return ComposeScene(_scene);

        using var frame = SKBitmap.Decode(_frames[_frame]);
        if (frame == null) return null;

        var (width, height) = ButtonImageRenderer.PanelViewSize(_portrait);
        var panel = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(panel);
        canvas.Clear(SKColors.Black);
        canvas.DrawBitmap(frame, new SKRect(0, 0, panel.Width, panel.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
        DrawOverlays(canvas, _portrait);

        return panel;
    }

    private SKBitmap ComposeScene(DeckScene scene)
    {
        var (width, height) = ButtonImageRenderer.PanelViewSize(_portrait);
        var panel = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(panel);
        scene.DrawUnder(canvas);

        // something moves and shines behind the labels: a shade under every key that has one keeps it readable
        using var shade = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(SceneShade) };
        for (int key = 0; key < Keys; key++)
        {
            if (_overlayPng[key] == null) continue;
            var (x, y) = KeyOrigin(key, _portrait);
            canvas.DrawRoundRect(new SKRect(x, y, x + ButtonImageRenderer.ButtonWidth, y + ButtonImageRenderer.ButtonHeight), 12, 12, shade);
        }

        DrawOverlays(canvas, _portrait);
        scene.DrawOver(canvas);
        return panel;
    }

    /// <summary>How dark a scene is under a key with a label or an icon (of 255).</summary>
    private const byte SceneShade = 120;

    /// <summary>Lays what the keys add on top of a picture of the whole deck.</summary>
    internal void DrawOverlays(SKCanvas canvas, bool portrait)
    {
        lock (_lock)
        {
            if (_disposed) return;
            for (int key = 0; key < Keys; key++)
            {
                var overlay = OverlayOf(key);
                if (overlay == null) continue;

                var (x, y) = KeyOrigin(key, portrait);
                canvas.DrawBitmap(overlay, new SKRect(x, y, x + overlay.Width, y + overlay.Height), new SKSamplingOptions(SKFilterMode.Nearest), null);
            }
        }
    }

    private SKBitmap? OverlayOf(int key)
    {
        if (_overlay[key] != null) return _overlay[key];
        var png = _overlayPng[key];
        if (png == null) return null;

        return _overlay[key] = SKBitmap.Decode(png);
    }

    private static byte[] Encode(SKBitmap bitmap, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = JpegEncoding.Encode(image, quality);
        return data.ToArray();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            DropScene();
            _timer?.Dispose();
            _refreshTimer?.Dispose();
            foreach (var bitmap in _overlay) bitmap?.Dispose();
            Array.Clear(_overlay);
        }
    }
}
