using System;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// LED level (T-18): the brightness of a control's LED follows the value it sets – a fader's position, or the main volume a knob sets. The
/// brightness the user chose is the most the LED gets; a LED that follows a value that is 0 is off. Off unless the user switches it on per control.
/// </summary>
public partial class CanvasViewModel
{
    private global::Avalonia.Threading.DispatcherTimer? _knobLevelTimer;

    /// <summary>One fader LED level: the chosen brightness scaled by the fader position (or just the chosen brightness when it does not follow).</summary>
    internal byte SliderLedBrightness(SliderItemViewModel slider) =>
        slider.LedFollowsValue ? Scaled(Lit(slider.Brightness), slider.Percent) : slider.Brightness;

    /// <summary>The ring brightness of a knob: its own (or full when a rule lights it from 0), scaled by the volume it follows.</summary>
    internal byte KnobLedBrightness(KnobItemViewModel knob, bool ruled)
    {
        byte brightness = ruled && knob.Brightness == 0 ? (byte)100 : knob.Brightness;
        return knob.LedFollowsValue ? Scaled(Lit(brightness), knob.LedLevel) : brightness;
    }

    private static byte Scaled(byte brightness, int percent) =>
        (byte)Math.Clamp((int)Math.Round(brightness * Math.Clamp(percent, 0, 100) / 100.0), 0, 100);

    /// <summary>Shows a fader's LED in its colour at the level it should have now.</summary>
    internal void PushSliderLed(SliderItemViewModel slider) =>
        SendColour(slider.ColorHex, SliderLedBrightness(slider), (r, g, b) => _deviceService.SetSliderLedColor(slider.Index, r, g, b));

    /// <summary>Reads the main volume for the knobs that follow it. <paramref name="push"/>: also redraw the rings whose level changed.</summary>
    internal void RefreshKnobLevels(bool push)
    {
        foreach (var knob in Knobs)
        {
            if (!knob.LedFollowsValue || knob.RotateAction != RollerActionType.MasterVolume) continue;

            byte level = (byte)Math.Clamp((int)Math.Round(_audioService.GetMasterPlaybackVolume() * 100f), 0, 100);
            if (level == knob.LedLevel) continue;

            knob.LedLevel = level;
            if (push) PushKnobLed(knob);
        }
    }

    /// <summary>
    /// The media key that a turn sends is handled by Windows a moment later, so the volume is read after a short pause (one read for a run of
    /// turns), not at once.
    /// </summary>
    private void ScheduleKnobLevelRefresh()
    {
        if (_disposed) return;

        _knobLevelTimer ??= new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _knobLevelTimer.Tick -= OnKnobLevelTick;
        _knobLevelTimer.Tick += OnKnobLevelTick;
        _knobLevelTimer.Stop();
        _knobLevelTimer.Start();
    }

    internal bool IsKnobLevelRefreshPending => _knobLevelTimer?.IsEnabled == true;

    internal void OnKnobLevelTick(object? sender, EventArgs e)
    {
        _knobLevelTimer?.Stop();
        if (!_disposed) RefreshKnobLevels(push: true);
    }

    private void OnSliderLedLevelChanged(SliderItemViewModel slider)
    {
        PushSliderLed(slider);
        ScheduleAutoSave();
    }

    private void OnKnobLedLevelChanged(KnobItemViewModel knob)
    {
        RefreshKnobLevels(push: false);
        PushKnobLed(knob);
        ScheduleAutoSave();
    }

    private void DisposeLedLevel()
    {
        _knobLevelTimer?.Stop();
        _knobLevelTimer = null;
    }
}
