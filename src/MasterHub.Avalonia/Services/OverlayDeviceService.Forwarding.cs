using System;
using System.Collections.Generic;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;

namespace MasterHub.Avalonia.Services;

/// <summary>Everything the layers do not touch goes straight to the deck.</summary>
public sealed partial class OverlayDeviceService
{
    public event Action<int, bool>? KeyStateChanged;
    public event Action<int, byte, int>? SliderValueChanged;
    public event Action<int, int>? RollerRotated;
    public event Action<int, int>? KnobRotated;
    public event Action<int, bool>? KnobPressed;
    public event Action<int>? DialRotated;
    public event Action<bool>? DialPressed;
    public event Action<DeckOrientation>? BaseOrientationChanged;
    public event Action<DeckRotationAngle>? EffectiveRotationChanged;
    public event Action<bool>? StandbyStateChanged;
    public event Action? DevicesUpdated;

    private void ForwardEvents()
    {
        _inner.SliderValueChanged += (i, raw, percent) => SliderValueChanged?.Invoke(i, raw, percent);
        _inner.RollerRotated += (i, direction) => RollerRotated?.Invoke(i, direction);
        _inner.KnobRotated += (i, delta) => KnobRotated?.Invoke(i, delta);
        _inner.KnobPressed += (i, pressed) => KnobPressed?.Invoke(i, pressed);
        _inner.DialRotated += delta => DialRotated?.Invoke(delta);
        _inner.BaseOrientationChanged += o => BaseOrientationChanged?.Invoke(o);
        _inner.EffectiveRotationChanged += a => EffectiveRotationChanged?.Invoke(a);
        _inner.StandbyStateChanged += s => StandbyStateChanged?.Invoke(s);
        _inner.DevicesUpdated += () => DevicesUpdated?.Invoke();
    }

    public bool IsKeypadConnected => _inner.IsKeypadConnected;
    public bool IsSliderConnected => _inner.IsSliderConnected;
    public bool IsRollerConnected => _inner.IsRollerConnected;
    public bool IsBaseConnected => _inner.IsBaseConnected;
    public bool IsKnobConnected => _inner.IsKnobConnected;
    public bool IsDialConnected => _inner.IsDialConnected;
    public bool IsStandby => _inner.IsStandby;
    public byte CurrentBrightness => _inner.CurrentBrightness;
    public bool IsPaused => _inner.IsPaused;
    public IReadOnlyList<string> UnresponsiveModules => _inner.UnresponsiveModules;
    public System.Threading.Tasks.Task<ModuleRestartResult> RestartModuleAsync(string displayName) => _inner.RestartModuleAsync(displayName);
    public DeckOrientation HardwareBaseOrientation => _inner.HardwareBaseOrientation;
    public DeckRotationAngle EffectiveRotationAngle => _inner.EffectiveRotationAngle;
    public DeckRotationMode RotationMode { get => _inner.RotationMode; set => _inner.RotationMode = value; }
    public int ManualRotationAngle { get => _inner.ManualRotationAngle; set => _inner.ManualRotationAngle = value; }
    public IReadOnlyList<DeviceInfo> ConnectedDevices => _inner.ConnectedDevices;

    public void Initialize() => _inner.Initialize();
    public void SetBrightness(byte brightness) => _inner.SetBrightness(brightness);
    public void SetKeypadBacklight(byte brightness) => _inner.SetKeypadBacklight(brightness);
    public void FlashKey(int keyIndex, byte r, byte g, byte b) => _inner.FlashKey(keyIndex, r, g, b);
    public void ToggleStandby() => _inner.ToggleStandby();
    public System.Threading.Tasks.Task SetPausedAsync(bool paused) => _inner.SetPausedAsync(paused);
    public void SetSliderLedColor(int sliderIndex, byte r, byte g, byte b) => _inner.SetSliderLedColor(sliderIndex, r, g, b);
    public void SetBaseLedColor(byte r, byte g, byte b) => _inner.SetBaseLedColor(r, g, b);
    public void SetBaseLedMode(LedEffect effect) => _inner.SetBaseLedMode(effect);
    public void SetSliderLedMode(int sliderIndex, LedEffect effect) => _inner.SetSliderLedMode(sliderIndex, effect);
    public void SetLedSpeed(byte speed) => _inner.SetLedSpeed(speed);
    public void SetRollerLedColor(int rollerIndex, byte r, byte g, byte b) => _inner.SetRollerLedColor(rollerIndex, r, g, b);
    public void SetKnobLedColor(int knobIndex, byte r, byte g, byte b) => _inner.SetKnobLedColor(knobIndex, r, g, b);
    public void SetKnobLedBrightness(int knobIndex, byte brightness) => _inner.SetKnobLedBrightness(knobIndex, brightness);
    public void SetKnobLedMode(int knobIndex, MasterHub.Core.Profiles.KnobLedMode mode) => _inner.SetKnobLedMode(knobIndex, mode);
    public void SetDialBrightness(byte brightness) => _inner.SetDialBrightness(brightness);
}
