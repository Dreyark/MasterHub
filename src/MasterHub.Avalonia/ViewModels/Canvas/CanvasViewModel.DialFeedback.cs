using System;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;
using MasterHub.Core.Overlay;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// T-19: a fader or a turned knob shows the value it just set as a ring on the dial. Off unless the user switches it on in Settings.
/// </summary>
public partial class CanvasViewModel
{
    private readonly IDeckOverlayService? _overlay;
    private global::Avalonia.Threading.DispatcherTimer? _dialValueTimer;
    private RollerActionType _dialValueAction;

    private bool ShowsValuesOnDial => _overlay != null && _profileService.GetAppSettings().ShowValuesOnDial;

    private void ShowFaderValue(SliderItemViewModel slider, int percent)
    {
        if (!ShowsValuesOnDial) return;

        // the target is written with a picture in front ("🔊 …"), which the title does not need
        string caption = new string((slider.SelectedTarget ?? "").SkipWhile(c => !char.IsLetterOrDigit(c)).ToArray());
        _overlay!.ShowValue(caption, percent);
    }

    /// <summary>
    /// The media key a turn sends is handled by Windows a moment later, so the value is read after a short pause (one read for a run of turns).
    /// </summary>
    private void ScheduleDialValue(RollerActionType action)
    {
        if (action is not (RollerActionType.MasterVolume or RollerActionType.DeckBrightness) || _disposed || !ShowsValuesOnDial) return;

        _dialValueAction = action;
        if (_dialValueTimer == null)
        {
            _dialValueTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _dialValueTimer.Tick += (_, _) => OnDialValueTick();
        }
        _dialValueTimer.Stop();
        _dialValueTimer.Start();
    }

    internal void OnDialValueTick()
    {
        _dialValueTimer?.Stop();
        if (_disposed || _overlay == null) return;

        try
        {
            if (_dialValueAction == RollerActionType.MasterVolume)
            {
                int volume = (int)Math.Round(_audioService.GetMasterPlaybackVolume() * 100f);
                _overlay.ShowValue(LocalizationService.Instance.GetString("DialValue_Volume", "Volume"), volume);
            }
            else
            {
                _overlay.ShowValue(LocalizationService.Instance.GetString("DialValue_Brightness", "Brightness"), KeypadBrightness);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[CanvasViewModel] dial value: {ex.Message}");
        }
    }

    private void DisposeDialFeedback() => _dialValueTimer?.Stop();
}
