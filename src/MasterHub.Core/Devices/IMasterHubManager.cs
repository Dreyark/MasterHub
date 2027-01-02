using System;
using System.Collections.Generic;
using MasterHub.Core.Models;

namespace MasterHub.Core.Devices;

/// <summary>
/// Primary hardware management service interface for Cooler Master MasterHub devices.
/// Handles USB discovery, hot-plugging, input event polling, and module state.
/// </summary>
public interface IMasterHubManager : IDisposable
{
    // Module connection states
    bool IsKeypadConnected { get; }
    bool IsSliderConnected { get; }
    bool IsRollerConnected { get; }
    bool IsBaseConnected { get; }
    bool IsKnobConnected { get; }
    bool IsDialConnected { get; }

    // Standby & Power
    bool IsStandby { get; }
    byte CurrentBrightness { get; }

    // Pause (T-34 #19), modules that do not answer (T-34 #13), what stays on the deck after the app (T-35 #5)
    bool IsPaused { get; }
    IReadOnlyList<string> UnresponsiveModules { get; }
    bool HandBackOnExit { get; set; }
    /// <summary>Lets Windows restart one of <see cref="UnresponsiveModules"/>; only when the user asked for it (T-35 #7).</summary>
    System.Threading.Tasks.Task<ModuleRestartResult> RestartModuleAsync(string displayName);
    void PauseDeck();
    void ResumeDeck();

    // Device inventory & input states
    List<DeviceInfo> ConnectedDevices { get; }
    IReadOnlyList<bool> CurrentKeyStates { get; }
    IReadOnlyList<byte> CurrentSliderValues { get; }
    Func<int, bool, byte[]>? CustomKeyImageProvider { get; set; }

    // Hardware Orientation & Rotation
    DeckOrientation HardwareBaseOrientation { get; }
    DeckRotationAngle EffectiveRotationAngle { get; }
    DeckRotationMode RotationMode { get; set; }
    int ManualRotationAngle { get; set; }

    // Events
    event Action<int, bool>? KeyStateChanged;               // keyIndex 0..14, isPressed
    event Action<int, byte, int>? SliderValueChanged;       // sliderIndex 0..4, raw 0..255, percent 0..100
    event Action<int, int>? RollerRotated;                  // rollerIndex 0=Left, 1=Right; direction +1=Up, -1=Down
    event Action<int, int>? KnobRotated;                    // knobIndex 0..2, delta +1=CW, -1=CCW
    event Action<int, bool>? KnobPressed;                   // knobIndex 0..2, isPressed
    event Action<int>? DialRotated;                         // delta +1=CW, -1=CCW
    event Action<bool>? DialPressed;                        // isPressed
    event Action<DeckOrientation>? BaseOrientationChanged;  // sprzętowa zmiana orientacji podstawki
    event Action<DeckRotationAngle>? EffectiveRotationChanged; // zmiana efektywnego kąta obrotu decka
    event Action<string>? LogMessage;
    event Action<List<DeviceInfo>>? DevicesDiscovered;
    event Action<bool>? StandbyStateChanged;
    event Action<string>? ModuleUnresponsive;               // Keys/Dial nie odpowiada po handshake (nazwa modułu)

    // Control methods
    void Start();
    void DiscoverAndConnect();
    void SyncConnectedDevices();
    void EnterStandby();
    void WakeUp();
    void SetBacklight(byte brightness);
    void SetKeypadBrightness(byte brightness);
    void SetLedColor(byte r, byte g, byte b);
    void SetSliderLedColor(int sliderIndex, byte r, byte g, byte b);
    void SetSliderLedBrightness(int sliderIndex, byte brightness);
    void SetBaseLedColor(byte r, byte g, byte b);
    void SetBaseLedBrightness(byte brightness);
    void SetRollerLedColor(int rollerIndex, byte r, byte g, byte b);
    void SetRollerLedBrightness(int rollerIndex, byte brightness);
    void SetKnobLedColor(int knobIndex, byte r, byte g, byte b);
    void SetKnobLedBrightness(int knobIndex, byte brightness);
    void SetKnobLedMode(int knobIndex, MasterHub.Core.Profiles.KnobLedMode mode);

    // Efekty świetlne podstawy i suwaków (T-18); LED-y pojedyncze i rolki nie są adresowalne.
    void SetBaseLedMode(LedEffect effect);
    void SetSliderLedMode(int sliderIndex, LedEffect effect);
    void SetLedSpeed(byte speed);
    void SetDialBrightness(byte brightness);
    void SetDialColor(byte r, byte g, byte b);
    void SetDialImage(byte[] jpeg);
    System.Threading.Tasks.Task<bool> SetDialImageAsync(byte[] imageBytes);
    void UpdateKeyDisplay(int keyIndex, bool isPressed);
    void SetKeyImage(int keyIndex, byte[] jpeg);
    /// <summary>Shows a colour on one key for a moment, then what was there before (T-34 #18).</summary>
    void FlashKey(int keyIndex, byte r, byte g, byte b);
    void SetPanoramicWallpaper(byte[] jpeg);
    System.Threading.Tasks.Task<bool> SetPanoramicWallpaperAsync(byte[] imageBytes);
    void InitializeKeypadDisplay();
}
