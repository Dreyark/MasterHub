using System;
using System.Diagnostics;
using System.Threading.Tasks;
using MasterHub.Core.Models;
using MasterHub.Core.Rendering;

namespace MasterHub.Core.Devices;

/// <summary>A short colour on a key as the instant answer to a press (T-34 #18): one small command instead of a whole picture.</summary>
public partial class MasterHubManager
{
    /// <summary>How long the colour stays when no new picture of the key takes its place.</summary>
    private const int FlashMs = 160;

    private readonly int[] _flashTurn = new int[15];
    private bool _flashTimeLogged;

    /// <summary>
    /// Shows a colour on one key for a moment and puts back what was there. Returns at once. Does nothing when the driver does not know what
    /// the key shows, because then it could not put it back.
    /// </summary>
    public void FlashKey(int keyIndex, byte r, byte g, byte b) => _ = Task.Run(() => FlashKeyAsync(keyIndex, r, g, b));

    /// <summary>The time between the colour and the way back.</summary>
    internal virtual Task FlashPause() => Task.Delay(FlashMs);

    private bool MayDrawKeys => !_disposed && !_isStandby && _hKeypad is { IsValid: true } && !_holds.IsHeld(MasterHubModuleType.KeyDeck15);

    internal async Task FlashKeyAsync(int keyIndex, byte r, byte g, byte b)
    {
        if ((uint)keyIndex >= (uint)_flashTurn.Length) return;
        try
        {
            int turn;
            lock (_keypadLock)
            {
                if (!MayDrawKeys || !_keyImages.Cover(keyIndex)) return;
                turn = ++_flashTurn[keyIndex];
                long started = Stopwatch.GetTimestamp();
                _hKeypad!.DisplayColorOnButton((byte)KeyOrientationHelper.LogicalToPhysicalIndex(keyIndex, (int)_effectiveRotationAngle), r, g, b);
                if (!_flashTimeLogged)
                {
                    _flashTimeLogged = true;
                    Log($"[PERFORMANCE] Colour on a key: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms");
                }
            }

            await FlashPause().ConfigureAwait(false);

            lock (_keypadLock)
            {
                // pressed again meanwhile: the last press takes the colour off. Asleep or taken by a test: nothing is remembered any more.
                if (_flashTurn[keyIndex] == turn && MayDrawKeys) TakeColourOff(keyIndex);
            }
        }
        catch (Exception ex)
        {
            Log($"Colour on key #{keyIndex + 1} failed: {ex.Message}");
        }
    }

    private void TakeColourOff(int keyIndex)
    {
        var (panel, keys) = _keyImages.Uncover(keyIndex);
        if (panel != null)
        {
            int result = _hKeypad!.DisplayPanoramicPicture(panel, panel.Length);
            ReportPictureResult(MasterHubModuleType.KeyDeck15, result);
            if (result != 0) _keyImages.Clear();   // whatever the app sends next goes out
        }
        foreach (var (key, jpeg, angle) in keys)
        {
            byte[] turned = angle != 0 ? ButtonImageRenderer.RotateJpeg(jpeg, angle) : jpeg;
            if (SendKeyPicture((byte)KeyOrientationHelper.LogicalToPhysicalIndex(key, angle), turned) != 0) _keyImages.Forget(key);
        }
    }
}
