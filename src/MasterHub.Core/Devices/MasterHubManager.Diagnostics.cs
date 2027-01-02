using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using MasterHub.Core.Rendering;

namespace MasterHub.Core.Devices;

/// <summary>The module test, its hold on a module, the two verified reads and the send counters (T-29).</summary>
public partial class MasterHubManager : IDiagnosticsHardware
{
    private readonly ModuleHolds _holds = new();

    private long _keyWrites;
    private long _keyWriteTicks;
    private long _dialWrites;

    public event Action<MasterHubModuleType, HardwareFaultKind, string>? HardwareFault;

    public DeckCounters Counters => new(
        Interlocked.Read(ref _keyWrites), _keyImages.Skipped,
        Interlocked.Read(ref _keyWriteTicks) * 1000 / Stopwatch.Frequency,
        Interlocked.Read(ref _dialWrites), _leds.SentCount, _leds.SkippedUnchangedCount);

    private static readonly MasterHubModuleType[] TestableModules =
    [
        MasterHubModuleType.BaseStation, MasterHubModuleType.KeyDeck15, MasterHubModuleType.Fader5,
        MasterHubModuleType.RollerDial, MasterHubModuleType.Knob3, MasterHubModuleType.DialDisplay
    ];

    public IReadOnlyList<ModuleStatus> ModuleStatuses
    {
        get
        {
            DeviceInfo[] known;
            try { known = ConnectedDevices.ToArray(); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { known = []; }   // hot-plug changed the list

            return TestableModules.Select(m =>
            {
                string serial = known.FirstOrDefault(d => d != null && d.ModuleType == m)?.SerialNumber ?? "";
                return new ModuleStatus(m, ModuleHandle(m) is { IsValid: true }, serial, _silent.NameOf(serial));
            }).ToList();
        }
    }

    private MasterHubDeviceHandle? ModuleHandle(MasterHubModuleType module) => module switch
    {
        MasterHubModuleType.BaseStation => _hBase,
        MasterHubModuleType.KeyDeck15 => _hKeypad,
        MasterHubModuleType.Fader5 => _hSlider,
        MasterHubModuleType.RollerDial => _hRoller,
        MasterHubModuleType.Knob3 => _hKnob,
        MasterHubModuleType.DialDisplay => _hDial,
        _ => null
    };

    private static MasterHubModuleType ModuleOf(LedDevice device) => device switch
    {
        LedDevice.Base => MasterHubModuleType.BaseStation,
        LedDevice.Faders => MasterHubModuleType.Fader5,
        LedDevice.Rollers => MasterHubModuleType.RollerDial,
        _ => MasterHubModuleType.Knob3
    };

    public bool IsModuleHeld(MasterHubModuleType module) => _holds.IsHeld(module);

    public bool HoldModule(MasterHubModuleType module)
    {
        if (_disposed || _isStandby || ModuleHandle(module) is not { IsValid: true }) return false;
        if (!_holds.IsHeld(module)) _leds.Invalidate();   // the first test colour must go out even if "nothing changed"
        _holds.Hold(module);
        return true;
    }

    public void ReleaseModule(MasterHubModuleType module)
    {
        // A test colour also fills the strips between the keys, which no key picture covers: black the panel first,
        // while the module is still held, so nothing of the app's can be wiped by it.
        if (module == MasterHubModuleType.KeyDeck15 && _holds.IsHeld(module) && !_disposed && !_isStandby
            && ModuleHandle(module) is { IsValid: true } keys)
        {
            lock (_keypadLock) keys.FillScreen(0, 0, 0);
        }

        _holds.Release(module);
        _leds.Invalidate();
        _dialImage.Clear();
        _keyImages.Clear();   // the screens show test colours: whatever the app sends next has to go out
    }

    /// <summary>
    /// Queues a light command of the app; dropped while a test holds that module and while the deck sleeps (the app sends the
    /// lights of its profile again after every wake-up).
    /// </summary>
    private void Led(LedCommand command)
    {
        if (_isStandby || _holds.IsHeld(ModuleOf(command.Device))) return;
        _leds.Submit(command);
    }

    public int ShowTestColour(MasterHubModuleType module, int index, byte r, byte g, byte b)
    {
        if (_disposed || _isStandby || !_holds.IsHeld(module) || ModuleHandle(module) is not { IsValid: true } handle) return 7;

        switch (module)
        {
            case MasterHubModuleType.KeyDeck15:
                lock (_keypadLock)
                {
                    _keyImages.Clear();
                    if (index < 0) return handle.FillScreen(r, g, b);
                    if (index >= 15) return -1;
                    int physical = KeyOrientationHelper.LogicalToPhysicalIndex(index, (int)_effectiveRotationAngle);
                    return handle.DisplayColorOnButton((byte)physical, r, g, b);
                }

            case MasterHubModuleType.DialDisplay:
                lock (_dialLock)
                {
                    _dialImage.Clear();
                    return handle.FillDialColor(r, g, b);
                }

            case MasterHubModuleType.BaseStation:
                return TestLed(LedDevice.Base, 0, r, g, b);   // the edge light is only addressed as index 0

            case MasterHubModuleType.Fader5:
                return TestLed(LedDevice.Faders, AllOrIndex(index, 5), r, g, b);

            case MasterHubModuleType.Knob3:
                return TestLed(LedDevice.Knobs, AllOrIndex(index, 3), r, g, b);

            default:
                return -1;   // the roller module has no lights
        }
    }

    // Test commands go through the same scheduler as the app's, so the module is never flooded.
    private int TestLed(LedDevice device, byte index, byte r, byte g, byte b)
    {
        _leds.Submit(new LedCommand(device, index, LedKind.Mode, (byte)LedEffect.Static));
        _leds.Submit(new LedCommand(device, index, LedKind.Color, r, g, b));
        _leds.Submit(new LedCommand(device, index, LedKind.Brightness, Math.Max((byte)1, _currentBrightness)));
        return 0;
    }

    public IReadOnlyList<ModuleRead> ReadModule(MasterHubModuleType module)
    {
        var reads = new List<ModuleRead>();
        if (_disposed || ModuleHandle(module) is not { IsValid: true } handle) return reads;

        if (module == MasterHubModuleType.Fader5)
        {
            var values = new byte[5];
            var watch = Stopwatch.StartNew();
            int result = handle.GetSliderValues(values);
            reads.Add(new ModuleRead("fader positions (0x33)", result == 0,
                result == 0 ? string.Join(" ", values) : $"code {result}", watch.ElapsedMilliseconds));
        }
        else if (module == MasterHubModuleType.BaseStation)
        {
            var watch = Stopwatch.StartNew();
            int result = handle.GetBaseOrientation(out var orientation);
            reads.Add(new ModuleRead("orientation (0x35)", result == 0,
                result == 0 ? orientation.ToString() : $"code {result}", watch.ElapsedMilliseconds));
        }

        return reads;
    }

    private void ReportPictureResult(MasterHubModuleType module, int result)
    {
        if (result != 0 && result != MasterHubDeviceHandle.ResultReleased)
            HardwareFault?.Invoke(module, HardwareFaultKind.PictureFailed, $"code {result}");
    }
}
