using System;
using System.Globalization;
using MasterHub.Core.Localization;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The clock and the live value on the dial (T-11). Both cost nothing without a dial: the clock rides on the monitor's slow tick, the value is
/// fetched by the same service as those of the keys. A running timer goes first, see <see cref="PushDial"/>.
/// </summary>
public partial class CanvasViewModel
{
    private string? _dialFaceSignature;   // what is on the dial now; null = no clock and no value

    /// <summary>The time of day, replaceable for tests.</summary>
    internal Func<DateTime> DialNow { get; set; } = () => DateTime.Now;

    private bool DialShowsClock => Dial?.ShownWidget == DialWidgets.Clock && _deviceService.IsDialConnected;

    private bool DialShowsLiveValue => _liveValues != null && Dial?.ShownWidget == DialWidgets.LiveValue && _deviceService.IsDialConnected;

    /// <summary>Follows the time or the value: draws only when what is shown has changed.</summary>
    internal void RefreshDialFace()
    {
        if (_disposed || _deviceService.IsStandby || !(DialShowsClock || DialShowsLiveValue)) return;   // drawn again on waking up
        if (TimerForDial() == null) DrawDialFace();
    }

    /// <summary>Draws the clock or the value; false when the dial shows neither.</summary>
    private bool DrawDialFace()
    {
        string color = Dial.Looks.AppliedColor ?? Dial.ColorHex;

        if (DialShowsClock)
        {
            var now = DialNow();
            if (!IsNewOnDial($"{now:yyyy-MM-dd HH:mm}|{LocalizationService.Instance.CurrentLanguageCode}|{color}")) return true;
            Dial.FaceText = now.ToString("HH:mm", CultureInfo.InvariantCulture);
            _deviceService.SetDialImage(ButtonImageRenderer.RenderDialClock(now, DialCulture(), color));
            return true;
        }

        if (!DialShowsLiveValue) return false;

        var live = Dial.ShownLiveSettings;
        var display = LiveValueFormatter.Render(_liveValues!.GetReading(live), live);
        if (display.Blink) EnsureLiveBlink();
        bool blinkOn = display.Blink && _liveBlinkOn;
        if (!IsNewOnDial($"{display}|{live.Caption}|{blinkOn}|{color}")) return true;
        Dial.FaceText = display.Value;
        _deviceService.SetDialImage(ButtonImageRenderer.RenderDialValue(display, color, blinkOn, live.Caption));
        return true;
    }

    private bool IsNewOnDial(string signature)
    {
        if (signature == _dialFaceSignature) return false;
        _dialFaceSignature = signature;
        return true;
    }

    private bool DialBlinks => DialShowsLiveValue && _liveValues!.GetReading(Dial.ShownLiveSettings).Imminent;

    /// <summary>The language of the app decides how the date is written; a language made by the user may have no culture.</summary>
    private static CultureInfo DialCulture()
    {
        try { return CultureInfo.GetCultureInfo(LocalizationService.Instance.CurrentLanguageCode); }
        catch (CultureNotFoundException) { return CultureInfo.CurrentCulture; }
    }

    /// <summary>The turn job "screens of the dial" (T-19), from the dial or any other control that turns.</summary>
    private void TurnDialFace(int direction)
    {
        if (Dial == null || !_deviceService.IsDialConnected || !Dial.TurnFace(direction)) return;
        UpdateMonitoringDemand();   // only the value on the screen is fetched
        PushDial();
    }

    private void OnDialFaceChanged()
    {
        if (_isApplyingProfile) return;   // the whole dial is drawn at the end
        UpdateMonitoringDemand();
        PushDial();
        ScheduleAutoSave();
    }
}
