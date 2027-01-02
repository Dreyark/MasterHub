using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using MasterHub.Core.Rendering;

namespace MasterHub.Core.Devices.Virtual;

/// <summary>
/// The deck of the test copy: the whole driver on six virtual modules, the dial included. It never looks at USB.
/// </summary>
public sealed class VirtualDeck : MasterHubManager, IVirtualDeck
{
    private readonly VirtualModule _keys = new(MasterHubModuleType.KeyDeck15, 0x01FE, "Virtual keys (15 LCD keys)");
    private readonly VirtualModule _dial = new(MasterHubModuleType.DialDisplay, 0x0206, "Virtual dial (240x240 screen)");
    private readonly VirtualModule _rollers = new(MasterHubModuleType.RollerDial, 0x0204, "Virtual rollers (2 rollers)", 2, 2);
    private readonly VirtualModule _knobs = new(MasterHubModuleType.Knob3, 0x0202, "Virtual knobs (3 knobs)", 3, 2);
    private readonly VirtualModule _faders;
    private readonly VirtualModule _base;
    private readonly VirtualModule[] _all;

    private readonly object _input = new();
    private readonly bool[] _keysDown = new bool[15];   // physical places
    private readonly bool[] _knobsDown = new bool[3];
    private readonly byte[] _positions = new byte[5];
    private volatile bool _upright;

    public VirtualDeck()
    {
        _faders = new(MasterHubModuleType.Fader5, 0x0200, "Virtual faders (5 faders)", 5, 1)
        {
            Reading = report =>
            {
                if (report[0] != 0x33) return 1;
                lock (_input) _positions.CopyTo(report, 2);
                return 0;
            }
        };
        _base = new(MasterHubModuleType.BaseStation, 0x01F6, "Virtual base", 1)
        {
            Reading = report =>
            {
                if (report[0] != 0x35) return 1;
                report[2] = (byte)(_upright ? 0 : 1);
                return 0;
            }
        };
        _all = [_base, _keys, _faders, _rollers, _knobs, _dial];
    }

    // ── the seams of the driver ─────────────────────────────────────────────────────────────

    internal override List<DeviceInfo> ScanUsbDevices() => _all.Where(m => m.IsAttached).Select(m => m.Info).ToList();

    internal override MasterHubDeviceHandle? OpenModule(DeviceInfo dev) =>
        _all.FirstOrDefault(m => m.IsAttached && m.Serial == dev.SerialNumber)?.Open();

    /// <summary>Windows knows nothing about these modules: a restart is taking the module off and putting it back.</summary>
    internal override DeviceRestartOutcome RestartDevice(DeviceInfo device)
    {
        Attach(device.ModuleType, false);
        Attach(device.ModuleType, true);
        return DeviceRestartOutcome.Done;
    }

    /// <summary>The pauses are for the firmware; there is none here.</summary>
    internal override void Wait(int milliseconds) { }

    // ── the person in front of it ───────────────────────────────────────────────────────────

    public IReadOnlyList<VirtualModuleState> Modules => _all.Select(m => new VirtualModuleState(m.Name, m.Type, m.IsAttached, m.IsOpen, m.SoftwareMode,
        m == _keys || m == _dial ? m.Backlight : null, m.Pictures, m.BrokenPictures, m.Lights)).ToList();

    public IReadOnlyList<int> Faders { get { lock (_input) return _positions.Select(p => (int)p).ToList(); } }

    public bool IsUpright => _upright;

    public async Task<bool> PressAsync(VirtualButton button, int index, TimeSpan hold, CancellationToken ct = default)
    {
        // the key stays the same one when the deck is turned while it is held
        int place = button == VirtualButton.Key ? KeyOrientationHelper.LogicalToPhysicalIndex(index, (int)EffectiveRotationAngle) : index;
        if (!Set(button, place, true)) return false;
        try { await Task.Delay(hold, ct).ConfigureAwait(false); }
        finally { Set(button, place, false); }
        return true;
    }

    private bool Set(VirtualButton button, int place, bool down)
    {
        lock (_input)
        {
            switch (button)
            {
                case VirtualButton.Key:
                    _keysDown[place] = down;
                    var report = new byte[6 + _keysDown.Length];
                    report[0] = 0x01;
                    for (int i = 0; i < _keysDown.Length; i++) report[6 + i] = (byte)(_keysDown[i] ? 1 : 0);
                    return _keys.Report(report);
                case VirtualButton.Knob:
                    _knobsDown[place] = down;
                    return _knobs.Report([0x01, 0x2A, 5, 0, 0x03, 3, .. _knobsDown.Select(d => (byte)(d ? 1 : 0))]);
                default:
                    return _dial.Report(0x01, 0x44, 3, 0, 0x04, 1, (byte)(down ? 1 : 0));
            }
        }
    }

    public async Task<bool> TurnAsync(VirtualWheel wheel, int index, int steps, TimeSpan pause, CancellationToken ct = default)
    {
        for (int i = 0; i < Math.Abs(steps); i++)
        {
            if (i > 0) await Task.Delay(pause, ct).ConfigureAwait(false);
            if (!Step(wheel, index, steps > 0)) return false;
        }
        return true;
    }

    private bool Step(VirtualWheel wheel, int index, bool forward)
    {
        const byte still = 0xFF;
        switch (wheel)
        {
            case VirtualWheel.Knob:
                byte[] knobs = [still, still, still];
                knobs[index] = (byte)(forward ? 1 : 0);
                return _knobs.Report([0x01, 0x2A, 5, 0, 0x00, 3, .. knobs]);
            case VirtualWheel.Roller:
                byte step = (byte)(forward ? 0 : 1);
                return _rollers.Report(0x01, 0, 2, 0, 0, 0, index == 1 ? step : still, index == 0 ? step : still);   // the right one comes first
            default:
                return _dial.Report(0x01, 0x44, 3, 0, 0x03, 1, (byte)(forward ? 0 : 1));
        }
    }

    public bool Slide(int fader, int percent)
    {
        lock (_input)
        {
            _positions[fader] = (byte)Math.Clamp(percent, 0, 100);
            return _faders.Report([0x01, 0x2A, 7, 0, 0x02, 5, .. _positions]);
        }
    }

    public void Attach(MasterHubModuleType module, bool attached)
    {
        if (_all.FirstOrDefault(m => m.Type == module) is not { } found) return;
        lock (_input)
        {
            if (!attached && found == _keys) Array.Clear(_keysDown);
            if (!attached && found == _knobs) Array.Clear(_knobsDown);
        }
        found.IsAttached = attached;
        SyncConnectedDevices();
    }

    public bool Tilt(bool upright)
    {
        _upright = upright;
        return _base.Report(0x01, 0x2B, 2, 0x01, (byte)(upright ? 0 : 1));
    }

    public byte[]? Picture() => VirtualDeckPicture.Draw(_keys.IsAttached ? _keys.Seen : null, _dial.IsAttached ? _dial.Seen : null, (int)EffectiveRotationAngle);

    public override void Dispose()
    {
        base.Dispose();   // hands the modules back first
        foreach (var module in _all) module.Dispose();
    }
}
