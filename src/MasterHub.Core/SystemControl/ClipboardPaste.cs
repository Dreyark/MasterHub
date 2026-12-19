using System;
using System.Threading.Tasks;

namespace MasterHub.Core.SystemControl;

/// <summary>What the clipboard holds, as far as a paste key cares.</summary>
internal enum ClipboardKind
{
    Empty,
    Text,
    /// <summary>Something that cannot be put back afterwards (a picture, files) – or the clipboard cannot be opened.</summary>
    Other,
}

internal interface IClipboardAccess
{
    ClipboardKind Read(out string text);
    bool SetText(string text);
    void Clear();
    /// <summary>Changes with every change of the clipboard, whoever makes it.</summary>
    uint Sequence { get; }
}

/// <summary>
/// "Paste text" without losing what the user had copied: the text goes through the clipboard and the previous content is
/// put back a moment later. When that is not possible the caller types the text instead.
/// </summary>
internal sealed class ClipboardPaste
{
    /// <summary>The program in front reads the clipboard some time after Ctrl+V; restoring earlier would paste the old text.</summary>
    public static readonly TimeSpan RestoreDelay = TimeSpan.FromMilliseconds(500);

    private readonly object _lock = new();
    private readonly IClipboardAccess _clipboard;
    private readonly Action _sendPaste;
    private readonly Action<TimeSpan, Action> _later;

    // the restore that is still owed: what was there before, and the change number our own text got
    private (ClipboardKind Kind, string Text)? _original;
    private uint _ours;

    public ClipboardPaste(IClipboardAccess clipboard, Action sendPaste, Action<TimeSpan, Action>? later = null)
    {
        _clipboard = clipboard;
        _sendPaste = sendPaste;
        _later = later ?? ((delay, action) => _ = Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default));
    }

    /// <summary>False when nothing was pasted (the clipboard is left as it was).</summary>
    public bool TryPaste(string text)
    {
        lock (_lock)
        {
            var kind = _clipboard.Read(out string previous);
            // a second press before the restore: the clipboard holds our own text, the user's is the one saved earlier
            var original = _original is { } pending && _clipboard.Sequence == _ours ? pending : (kind, previous);
            if (original.Item1 == ClipboardKind.Other) return false;
            if (!_clipboard.SetText(text)) return false;

            _original = original;
            _ours = _clipboard.Sequence;
            uint mine = _ours;
            _sendPaste();
            _later(RestoreDelay, () => Restore(mine));
            return true;
        }
    }

    private void Restore(uint mine)
    {
        lock (_lock)
        {
            if (mine != _ours || _original is not { } original) return;   // a later press restores
            _original = null;
            if (_clipboard.Sequence != mine) return;                      // something new was copied meanwhile: keep it
            if (original.Kind == ClipboardKind.Text) _clipboard.SetText(original.Text);
            else _clipboard.Clear();
        }
    }
}
