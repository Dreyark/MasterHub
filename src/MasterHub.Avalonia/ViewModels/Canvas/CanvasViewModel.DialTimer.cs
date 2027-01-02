using System.Linq;
using MasterHub.Core.Rendering;
using MasterHub.Core.Timers;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// What the dial shows: its picture or colour, a clock or a live value (<see cref="DrawDialFace"/>), or the time left of a running timer when the dial is set to do so (T-13). Everything that
/// draws the dial goes through <see cref="PushDial"/>, so a colour or a new page cannot wipe a clock face and the picture always comes back.
/// </summary>
public partial class CanvasViewModel
{
    private const string DialWorkColor = "#F97316";
    private const string DialShortBreakColor = "#22C55E";
    private const string DialLongBreakColor = "#3B82F6";

    private TimerKey? _lastTimer;            // the timer a key was pressed for last: it wins when several run
    private string? _dialTimerSignature;     // what is on the dial now; null = no timer

    /// <summary>Draws the dial again from the start.</summary>
    internal void PushDial()
    {
        if (Dial == null) return;
        _dialTimerSignature = null;
        _dialFaceSignature = null;
        if (TimerForDial() is { } timer)
        {
            DrawDialTimer(timer);
            return;
        }
        if (DrawDialFace()) return;

        Dial.FaceText = null;

        if (!string.IsNullOrEmpty(Dial.ImagePath) && System.IO.File.Exists(Dial.ImagePath))
        {
            byte[] dialJpeg = ButtonImageRenderer.RenderDialImage(Dial.ImagePath, "Cover");
            _ = _deviceService.SetDialImageAsync(dialJpeg);
        }
        else if (global::Avalonia.Media.Color.TryParse(Dial.Looks.AppliedColor ?? Dial.ColorHex, out var col))
        {
            _deviceService.SetDialColor(col.R, col.G, col.B);
        }
    }

    /// <summary>Follows the timers: draws only when the shown time changed, and gives the dial back when no timer runs any more.</summary>
    private void RefreshDialTimer()
    {
        if (_deviceService.IsStandby) return;   // the dial is drawn again on waking up
        if (TimerForDial() is { } timer) DrawDialTimer(timer);
        else if (_dialTimerSignature != null) PushDial();
    }

    private ActiveTimer? TimerForDial()
    {
        if (Dial is not { ShowTimers: true } || !_deviceService.IsDialConnected) return null;

        bool ringing = _timers.IsRinging;
        var shown = _timers.Active.Where(t => t.Snapshot.State == TimerState.Running || (ringing && t.Snapshot.State == TimerState.Finished)).ToList();
        return shown.FirstOrDefault(t => t.Key == _lastTimer) ?? shown.FirstOrDefault();
    }

    private void DrawDialTimer(ActiveTimer timer)
    {
        var s = timer.Snapshot;
        string color = s.State == TimerState.Finished ? ButtonImageRenderer.DialAlertColor
            : s.Kind != TimerKind.Pomodoro ? Dial.ColorHex
            : s.Phase switch
            {
                PomodoroPhase.Work => DialWorkColor,
                PomodoroPhase.ShortBreak => DialShortBreakColor,
                _ => DialLongBreakColor
            };

        string signature = $"{timer.Key}|{s.State}|{s.Text}|{s.Phase}|{s.LapCount}|{color}";
        if (signature == _dialTimerSignature) return;
        _dialTimerSignature = signature;
        Dial.FaceText = s.Text;
        _deviceService.SetDialImage(ButtonImageRenderer.RenderDialTimer(s.Text, TimerTitleFor(s), s.Fraction, color));
    }

    private void OnDialShowTimersChanged()
    {
        PushDial();
        ScheduleAutoSave();
    }
}
