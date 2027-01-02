using System;
using System.Collections.Generic;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;

namespace MasterHub.Avalonia.Services;

/// <summary>
/// Serwis sprzętowy integrujący kontroler Cooler Master MasterHub z interfejsem Avalonia UI.
/// Odpowiada za bezpieczny marshaling zdarzeń sprzętowych na wątek UI.
/// </summary>
public interface IMasterHubDeviceService : IDisposable
{
    bool IsKeypadConnected { get; }
    bool IsSliderConnected { get; }
    bool IsRollerConnected { get; }
    bool IsBaseConnected { get; }
    bool IsKnobConnected { get; }
    bool IsDialConnected { get; }
    bool IsStandby { get; }
    byte CurrentBrightness { get; }

    /// <summary>The deck was given back to its own firmware; the app neither reads nor draws until it is resumed.</summary>
    bool IsPaused { get; }

    /// <summary>Modules that are plugged in but do not answer.</summary>
    IReadOnlyList<string> UnresponsiveModules { get; }

    /// <summary>Lets Windows restart a module that does not answer; Windows asks for permission first. Only after a click of the user.</summary>
    System.Threading.Tasks.Task<ModuleRestartResult> RestartModuleAsync(string displayName);

    DeckOrientation HardwareBaseOrientation { get; }
    DeckRotationAngle EffectiveRotationAngle { get; }
    DeckRotationMode RotationMode { get; set; }
    int ManualRotationAngle { get; set; }

    IReadOnlyList<DeviceInfo> ConnectedDevices { get; }

    event Action<int, bool>? KeyStateChanged;
    event Action<int, byte, int>? SliderValueChanged;
    event Action<int, int>? RollerRotated;
    event Action<int, int>? KnobRotated;
    event Action<int, bool>? KnobPressed;
    event Action<int>? DialRotated;
    event Action<bool>? DialPressed;
    event Action<DeckOrientation>? BaseOrientationChanged;
    event Action<DeckRotationAngle>? EffectiveRotationChanged;
    event Action<bool>? StandbyStateChanged;
    event Action? DevicesUpdated;

    void Initialize();
    void SetBrightness(byte brightness);
    void SetKeypadBacklight(byte brightness);
    void ToggleStandby();

    /// <summary>Pauses or takes back the deck, off the calling thread (connecting takes a second or two).</summary>
    System.Threading.Tasks.Task SetPausedAsync(bool paused);
    void SetKeyImage(int keyIndex, byte[] jpegData);
    /// <summary>Shows a colour on one key for a moment, then what was there before (T-34 #18).</summary>
    void FlashKey(int keyIndex, byte r, byte g, byte b);
    void SetPanoramicWallpaper(byte[] jpegData);
    System.Threading.Tasks.Task<bool> SetPanoramicWallpaperAsync(byte[] imageBytes);
    void SetSliderLedColor(int sliderIndex, byte r, byte g, byte b);
    void SetBaseLedColor(byte r, byte g, byte b);
    void SetBaseLedMode(MasterHub.Core.Devices.LedEffect effect);
    void SetSliderLedMode(int sliderIndex, MasterHub.Core.Devices.LedEffect effect);
    void SetLedSpeed(byte speed);
    void SetRollerLedColor(int rollerIndex, byte r, byte g, byte b);
    void SetKnobLedColor(int knobIndex, byte r, byte g, byte b);
    void SetKnobLedBrightness(int knobIndex, byte brightness);
    void SetKnobLedMode(int knobIndex, MasterHub.Core.Profiles.KnobLedMode mode);
    void SetDialBrightness(byte brightness);
    void SetDialColor(byte r, byte g, byte b);
    void SetDialImage(byte[] jpeg);
    System.Threading.Tasks.Task<bool> SetDialImageAsync(byte[] imageBytes);
}
