using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;
using MasterHub.Core.Overlay;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.Services;

/// <summary>
/// The dial layers (T-19) between the app and the deck. The app keeps drawing as if nothing happened; while a layer covers the dial (or a
/// question covers the keys) the newest picture is only remembered, and it is put back when the layer goes. While a question is open the
/// presses of the keys and of the dial answer it and do not reach the app.
/// On a deck without a dial they are on the keys (a notification on all of them, a status on the top row); a press on such a key takes
/// the message off (on the text of a question: dismisses it).
/// </summary>
public sealed partial class OverlayDeviceService : IMasterHubDeviceService
{
    /// <summary>The dial takes about 32 pictures a second: drawing faster only queues them up.</summary>
    private static readonly TimeSpan MinDialSpacing = TimeSpan.FromMilliseconds(36);

    private const int KeyCount = 15;
    private static readonly IReadOnlyDictionary<int, byte[]> NoKeys = new Dictionary<int, byte[]>();

    private readonly IMasterHubDeviceService _inner;
    private readonly IDeckOverlayService _overlay;
    private readonly Action<Action> _post;
    private readonly bool _paced;
    private readonly object _lock = new();

    private readonly byte[]?[] _keys = new byte[]?[KeyCount];
    private byte[]? _panorama;
    private Action? _dial;           // replays the last thing the app put on the dial
    private bool _dialCovered;
    private string? _shownQuestion;  // the question whose answers are on the keys
    private bool _drawing, _again, _redrawKeys;
    private IReadOnlyDictionary<int, byte[]> _message = NoKeys;    // keys that show a message (a deck without a dial)
    private IReadOnlyDictionary<int, byte[]> _question = NoKeys;   // keys that show the text of a question (the same)
    private OverlayContent? _messageShown;

    private readonly HashSet<int> _takenKeys = new();
    private bool _takenDialPress;

    /// <param name="post">Where the pictures of a layer are drawn (default: a worker thread, paced for the dial). Tests draw at once.</param>
    public OverlayDeviceService(IMasterHubDeviceService inner, IDeckOverlayService overlay, Action<Action>? post = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _paced = post == null;
        _post = post ?? (work => Task.Run(work));

        _inner.KeyStateChanged += OnKeyStateChanged;
        _inner.DialPressed += OnDialPressed;
        _inner.DevicesUpdated += OnDevicesUpdated;
        _inner.EffectiveRotationChanged += OnRotationChanged;
        _inner.StandbyStateChanged += OnStandbyChanged;
        ForwardEvents();
        _overlay.Changed += RequestDraw;
    }

    // ── input ───────────────────────────────────────────────────────────────────────────────

    private void OnKeyStateChanged(int keyIndex, bool isPressed)
    {
        if (isPressed)
        {
            if (_overlay.Current?.Kind == OverlayKind.Question)
            {
                _takenKeys.Add(keyIndex);
                if (_question.ContainsKey(keyIndex)) _overlay.Dismiss();
                else _overlay.AnswerWithKey(keyIndex);
                return;
            }
            if (_message.ContainsKey(keyIndex))
            {
                _takenKeys.Add(keyIndex);
                _overlay.DismissMessage();
                return;
            }
        }
        else if (_takenKeys.Remove(keyIndex))
        {
            return;   // the release of a press the question took (it may be over by now)
        }

        KeyStateChanged?.Invoke(keyIndex, isPressed);
    }

    private void OnDialPressed(bool isPressed)
    {
        if (isPressed)
        {
            if (_overlay.Current?.Kind == OverlayKind.Question)
            {
                _takenDialPress = true;
                _overlay.Dismiss();
                return;
            }
        }
        else if (_takenDialPress)
        {
            _takenDialPress = false;
            return;
        }

        DialPressed?.Invoke(isPressed);
    }

    // ── what the app draws ──────────────────────────────────────────────────────────────────

    public void SetKeyImage(int keyIndex, byte[] jpegData)
    {
        lock (_lock)
        {
            if (keyIndex >= 0 && keyIndex < KeyCount) _keys[keyIndex] = jpegData;
            if (_shownQuestion == null && !_message.ContainsKey(keyIndex)) _inner.SetKeyImage(keyIndex, jpegData);
        }
    }

    public void SetPanoramicWallpaper(byte[] jpegData)
    {
        lock (_lock)
        {
            RememberPanorama(jpegData);
            if (!KeysCovered) _inner.SetPanoramicWallpaper(jpegData);
        }
    }

    public Task<bool> SetPanoramicWallpaperAsync(byte[] imageBytes)
    {
        lock (_lock)
        {
            RememberPanorama(imageBytes);
            return KeysCovered ? Task.FromResult(true) : _inner.SetPanoramicWallpaperAsync(imageBytes);
        }
    }

    private bool KeysCovered => _shownQuestion != null || _message.Count > 0;

    private void RememberPanorama(byte[] jpeg)
    {
        _panorama = jpeg;
        Array.Clear(_keys);   // the panel replaces every key picture
    }

    public void SetDialColor(byte r, byte g, byte b)
    {
        lock (_lock)
        {
            _dial = () => _inner.SetDialColor(r, g, b);
            if (!_dialCovered) _dial();
        }
    }

    public void SetDialImage(byte[] jpeg)
    {
        lock (_lock)
        {
            _dial = () => _inner.SetDialImage(jpeg);
            if (!_dialCovered) _dial();
        }
    }

    public Task<bool> SetDialImageAsync(byte[] imageBytes)
    {
        lock (_lock)
        {
            _dial = () => _inner.SetDialImage(imageBytes);
            return _dialCovered ? Task.FromResult(true) : _inner.SetDialImageAsync(imageBytes);
        }
    }

    // ── what the layers draw ────────────────────────────────────────────────────────────────

    private void OnDevicesUpdated() => Redraw();
    private void OnRotationChanged(DeckRotationAngle _) => Redraw();
    private void OnStandbyChanged(bool standby) { if (!standby) Redraw(); }

    /// <summary>The deck forgot its pictures (re-plugged, turned, woken): draw the layer again, if there is one.</summary>
    internal void Redraw()
    {
        lock (_lock)
        {
            if (!_dialCovered && !KeysCovered) return;
            _redrawKeys = KeysCovered;
        }
        RequestDraw();
    }

    private void RequestDraw()
    {
        lock (_lock)
        {
            if (_drawing) { _again = true; return; }
            _drawing = true;
        }
        _post(Draw);
    }

    private void Draw()
    {
        while (true)
        {
            try { DrawCurrent(); }
            catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write("[Overlay] drawing failed: " + ex.Message); }

            if (_paced) Thread.Sleep(MinDialSpacing);   // changes that arrive meanwhile are drawn once, as the newest
            lock (_lock)
            {
                if (!_again) { _drawing = false; return; }
                _again = false;
            }
        }
    }

    private void DrawCurrent()
    {
        var content = _overlay.Current;
        byte[]? dialPicture = content == null ? null
            : ButtonImageRenderer.RenderDialOverlay(content.Title, content.Text, content.ColorHex, content.Percent);

        lock (_lock)
        {
            DrawKeys(content);

            if (dialPicture != null)
            {
                _dialCovered = true;
                _inner.SetDialImage(dialPicture);
            }
            else if (_dialCovered)
            {
                _dialCovered = false;
                if (_dial != null) _dial();
                else _inner.SetDialImage(ButtonImageRenderer.GetBlankDialJpeg());
            }
        }
    }

    private void DrawKeys(OverlayContent? content)
    {
        if (content?.Kind == OverlayKind.Value) return;   // a moment on the dial: the keys stay as they are

        bool noDial = !_inner.IsDialConnected && _inner.IsKeypadConnected;
        if (content?.Kind == OverlayKind.Question && content.Answers is { } answers)
        {
            if (_shownQuestion == content.QuestionId && !_redrawKeys) return;
            _shownQuestion = content.QuestionId;
            _redrawKeys = false;
            _message = NoKeys;
            _messageShown = null;
            _question = noDial ? ButtonImageRenderer.RenderQuestionKeys(content.Text, content.ColorHex) : NoKeys;

            var positions = QuestionLayout.KeysFor(answers.Count).ToList();
            byte[] blank = ButtonImageRenderer.GetBlankJpeg();
            for (int key = 0; key < KeyCount; key++)
            {
                int answer = positions.IndexOf(key);
                _inner.SetKeyImage(key, answer >= 0 ? ButtonImageRenderer.RenderAnswerKey(answers[answer], content.ColorHex)
                    : _question.TryGetValue(key, out var text) ? text
                    : blank);
            }
            return;
        }

        if (_shownQuestion != null)
        {
            _shownQuestion = null;
            _question = NoKeys;
            RestoreKeys(Enumerable.Range(0, KeyCount));
        }

        DrawMessage(noDial ? content : null);
    }

    private void DrawMessage(OverlayContent? message)
    {
        if (message == _messageShown && !_redrawKeys) return;
        _redrawKeys = false;
        _messageShown = message;

        var before = _message;
        _message = message == null ? NoKeys
            : message.Kind == OverlayKind.Notification ? ButtonImageRenderer.RenderDeckMessage(message.Title, message.Text, message.ColorHex)
            : ButtonImageRenderer.RenderStatusKeys(message.Title, message.Text, message.ColorHex);

        // keys the message no longer needs get their own picture back (those that stay are written again below)
        var freed = before.Keys.Where(key => !_message.ContainsKey(key)).ToList();
        if (freed.Count > 0) RestoreKeys(freed);
        foreach (var (key, picture) in _message.OrderBy(k => k.Key)) _inner.SetKeyImage(key, picture);
    }

    private void RestoreKeys(IEnumerable<int> keys)
    {
        if (_panorama != null) _inner.SetPanoramicWallpaper(_panorama);
        foreach (int key in keys)
        {
            if (_keys[key] is { } picture) _inner.SetKeyImage(key, picture);
            else if (_panorama == null) _inner.SetKeyImage(key, ButtonImageRenderer.GetBlankJpeg());
        }
    }

    public void Dispose()
    {
        _overlay.Changed -= RequestDraw;
        _inner.KeyStateChanged -= OnKeyStateChanged;
        _inner.DialPressed -= OnDialPressed;
        _inner.DevicesUpdated -= OnDevicesUpdated;
        _inner.EffectiveRotationChanged -= OnRotationChanged;
        _inner.StandbyStateChanged -= OnStandbyChanged;
        _inner.Dispose();
    }
}
