using System;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Moving keys (T-21d): the finished picture of a key is played as a short loop.</summary>
public partial class CanvasViewModel
{
    // what each moving key's loop was made from: an unchanged key is not started again
    private readonly byte[]?[] _motionStill = new byte[15][];
    private readonly KeyMotionKind[] _motionKind = new KeyMotionKind[15];

    /// <summary>The key's own animation; a status key that waits for the user pulses without one.</summary>
    private static KeyMotionKind WantedMotion(KeyItemViewModel key) =>
        key.Motion != KeyMotionKind.None ? key.Motion : key.AppStatusWaiting ? KeyMotionKind.Pulse : KeyMotionKind.None;

    /// <summary>The motion this key really gets now: none on a wallpaper deck, on plugin keys, or past the limit per page.</summary>
    private KeyMotionKind MotionFor(KeyItemViewModel key)
    {
        var wanted = WantedMotion(key);
        if (wanted == KeyMotionKind.None || IsPanoramicWallpaperActive || key.AssignedAction == DeckActionType.StreamDeckPluginAction)
            return KeyMotionKind.None;
        return Keys.Take(key.Index).Count(k => WantedMotion(k) != KeyMotionKind.None) < KeyMotion.MaxMovingKeys ? wanted : KeyMotionKind.None;
    }

    private void PlayMotion(KeyItemViewModel key, byte[] still, KeyMotionKind motion)
    {
        int i = key.Index;
        if (_animatedKeyRenderer.IsAnimating(i) && _motionKind[i] == motion && _motionStill[i] is { } last && last.AsSpan().SequenceEqual(still))
            return;

        _motionKind[i] = motion;
        _motionStill[i] = still;
        // the loop is tied to the clock: keys move together, and a redrawn key carries on where it was
        int phase = (int)(Environment.TickCount64 / (1000 / KeyMotion.FramesPerSecond) % KeyMotion.FrameCount);
        string? color = key.ToStyle() is { FrameColorHex.Length: > 0 } style ? style.FrameColorHex : key.BackgroundColorHex;
        _animatedKeyRenderer.PlayFrames(i, KeyMotion.Frames(still, motion, color, phase), KeyMotion.FramesPerSecond);
    }

    /// <summary>One key's motion changes which of the later ones are within the limit.</summary>
    private void RefreshOtherMovingKeys(KeyItemViewModel changed)
    {
        foreach (var other in Keys.Where(k => k.Index > changed.Index && WantedMotion(k) != KeyMotionKind.None).ToList())
            RenderKeyVisual(other, sendToHardware: true);
    }
}
