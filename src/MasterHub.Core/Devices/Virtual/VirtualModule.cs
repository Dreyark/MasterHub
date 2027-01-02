using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using MasterHub.Core.Models;
using MasterHub.Core.Native;

namespace MasterHub.Core.Devices.Virtual;

/// <summary>One light of a virtual module, as the last reports left it.</summary>
public readonly record struct VirtualLight(byte Mode, byte R, byte G, byte B, byte Brightness)
{
    public bool IsLit => Mode != 0 && Brightness > 0 && (Mode != (byte)LedEffect.Static || (R | G | B) != 0);
}

/// <summary>What the screen of a module shows: one colour, or a JPEG picture.</summary>
internal readonly record struct ScreenPart(byte R, byte G, byte B, byte[]? Jpeg);

/// <summary>
/// One module of the virtual deck. It understands the reports the driver sends (docs/HARDWARE_PROTOCOL.md) and remembers what a person would see
/// on it. It is not a copy of the firmware: it accepts everything and never hangs, so timing and faults stay a matter for the real deck.
/// </summary>
internal sealed class VirtualModule : IDisposable
{
    private readonly object _lock = new();
    private readonly VirtualLight[] _lights;
    private readonly byte _lightType;
    private readonly ScreenPart?[] _keys = new ScreenPart?[15];
    private ScreenPart _screen;
    private ModulePipe? _pipe;
    private MemoryStream? _transfer;
    private int _nextChunk;

    public VirtualModule(MasterHubModuleType type, ushort productId, string name, int lights = 0, byte lightType = 0)
    {
        Type = type;
        ProductId = productId;
        Name = name;
        _lights = new VirtualLight[lights];
        _lightType = lightType;
    }

    public MasterHubModuleType Type { get; }
    public ushort ProductId { get; }
    public string Name { get; }
    public string Serial => "VIRTUAL" + ProductId.ToString("X4");

    private volatile bool _attached = true;
    public bool IsAttached { get => _attached; set => _attached = value; }

    /// <summary>The app has the module open.</summary>
    public bool IsOpen => Volatile.Read(ref _pipe)?.Handle.IsValid == true;

    public DeviceInfo Info => new() { VendorId = 0x2516, ProductId = ProductId, SerialNumber = Serial, Name = Name, ModuleType = Type };

    /// <summary>Answers a feature read (the report is filled in): where the faders are, how the base lies.</summary>
    public Func<byte[], int> Reading { get; init; } = _ => 1;

    public bool SoftwareMode { get; private set; }
    public byte Backlight { get; private set; } = 100;
    public int Pictures { get; private set; }

    /// <summary>Pictures whose parts did not arrive in order.</summary>
    public int BrokenPictures { get; private set; }

    public IReadOnlyList<VirtualLight> Lights { get { lock (_lock) return _lights.ToArray(); } }

    public (ScreenPart Screen, ScreenPart?[] Keys, byte Backlight) Seen { get { lock (_lock) return (_screen, _keys.ToArray(), Backlight); } }

    public MasterHubDeviceHandle Open()
    {
        var pipe = new ModulePipe(ProductId, Serial, OnOutput);
        pipe.Handle.FeatureSink = OnFeature;
        pipe.Handle.FeatureSource = Reading;
        Interlocked.Exchange(ref _pipe, pipe)?.Dispose();
        return pipe.Handle;
    }

    public bool Report(params byte[] report) => Volatile.Read(ref _pipe)?.Report(report) == true;

    private int OnFeature(byte[] report)
    {
        lock (_lock)
        {
            switch (report[1])
            {
                case 0x3A or 0x49: SoftwareMode = report[2] == 1; break;
                case 0x34 or 0x44: Backlight = report[2]; break;
                case 0x36 or 0x46: Show(new ScreenPart(report[2], report[3], report[4], null)); break;
                case 0x37 when report[2] < _keys.Length: _keys[report[2]] = new ScreenPart(report[3], report[4], report[5], null); break;
            }
        }
        return 0;
    }

    /// <summary>The whole screen changes: nothing that was on a single key is left.</summary>
    private void Show(ScreenPart screen)
    {
        _screen = screen;
        Array.Clear(_keys);
    }

    private void OnOutput(byte[] report)
    {
        if (report.Length < 9 || report[0] != 0x02) return;
        lock (_lock)
        {
            switch (report[1])
            {
                case ReportBuilders.OpcodeKeyPicture or ReportBuilders.OpcodePanoramaPicture or ReportBuilders.OpcodeDialPicture: OnChunk(report); break;
                case 0x2C: OnLight(report, light => light with { Mode = report[4] }); break;
                case 0x2D: OnLight(report, light => light with { R = report[4], G = report[5], B = report[6] }); break;
                case 0x2E: OnLight(report, light => light with { Brightness = report[4] }); break;
            }
        }
    }

    private void OnLight(byte[] report, Func<VirtualLight, VirtualLight> change)
    {
        if (report[2] != _lightType) return;
        // 0xFF is every light of the module; the base listens to index 0 only
        bool all = report[3] == 0xFF && Type != MasterHubModuleType.BaseStation;
        for (int i = 0; i < _lights.Length; i++)
            if (all || report[3] == i) _lights[i] = change(_lights[i]);
    }

    private void OnChunk(byte[] report)
    {
        int index = report[2] | report[3] << 8, length = report[4] | report[5] << 8;
        if (index == 0)
        {
            if (_transfer != null) BrokenPictures++;   // the one before never ended
            _transfer = new MemoryStream();
            _nextChunk = 0;
        }
        if (_transfer == null) return;
        if (index != _nextChunk++ || 8 + length > report.Length)
        {
            BrokenPictures++;
            _transfer = null;
            return;
        }
        _transfer.Write(report, 8, length);
        if (report[7] != 1) return;

        var picture = new ScreenPart(0, 0, 0, _transfer.ToArray());
        _transfer = null;
        Pictures++;
        if (report[1] != ReportBuilders.OpcodeKeyPicture) Show(picture);
        else if (report[6] < _keys.Length) _keys[report[6]] = picture;
    }

    public void Dispose() => Interlocked.Exchange(ref _pipe, null)?.Dispose();
}
