using MasterHub.Core.Native;

namespace MasterHub.Core.Wooting;

/// <inheritdoc cref="IWootingService"/>
public sealed class WootingService : IWootingService
{
    private const ushort VendorId = 0x31E3, OlderVendorId = 0x03EB;
    private const int AnswerTimeoutMs = 200;

    // usage pages of the configuration interface (wooting-rgb-sdk, wooting-usb.c)
    private const ushort UsagePageV2 = 0x1337, UsagePageV3 = 0xFF55;

    // commands (wooting_enums.hpp, wooting-usb.h)
    internal const byte GetProfileIndex = 11, ActivateProfile = 23, RefreshColors = 29, ResetAll = 32, ReloadProfile = 38, GetProfileMetadata = 55;
    internal const byte StatusOk = 0x88;

    private readonly IHidDevices _devices;
    private readonly Lock _lock = new();
    private HidInterface? _keyboard;
    private int[] _slots = [0, 1, 2, 3];
    private int _profile;

    public WootingService() : this(new WindowsHidDevices()) { }

    internal WootingService(IHidDevices devices) => _devices = devices;

    public string ConnectedDeviceName { get; private set; } = "";

    public bool SwitchProfile(int profileIndex)
    {
        byte slot = (byte)Math.Clamp(profileIndex, 0, 3);
        lock (_lock)
        {
            if (!Activate(slot))
            {
                _keyboard = null;   // plugged into another port, for example: look for it once more
                if (!Activate(slot)) return false;
            }
            Send(ResetAll, 0, out _);
            Send(RefreshColors, slot, out _);

            _profile = ReadProfile() ?? slot;   // no answer: believe it
            return _profile == slot;
        }
    }

    public bool CycleProfile(int direction)
    {
        lock (_lock)
        {
            if (!Connect()) return false;
            _profile = ReadProfile() ?? _profile;   // it can also be changed on the keyboard
            int at = Array.IndexOf(_slots, _profile), step = direction >= 0 ? 1 : -1;
            return SwitchProfile(at < 0 ? _slots[0] : _slots[(at + step + _slots.Length) % _slots.Length]);
        }
    }

    /// <summary>Loads the profile from the memory of the keyboard and switches to it.</summary>
    private bool Activate(byte slot)
    {
        if (!Connect()) return false;
        Send(ReloadProfile, slot, out _);
        return Send(ActivateProfile, slot, out _);
    }

    private bool Connect()
    {
        if (_keyboard != null) return true;
        if (FindKeyboard() is not { } found) return false;

        _keyboard = found;
        ConnectedDeviceName = found.ProductName.Length > 0 ? found.ProductName : ModelName(found.ProductId);
        // only slots that are set up in Wootility answer with a profile
        int[] filled = [.. Enumerable.Range(0, 4).Where(slot => Send(GetProfileMetadata, (byte)slot, out var data) && data.Length > 0)];
        _slots = filled.Length > 0 ? filled : [0, 1, 2, 3];
        return true;
    }

    private HidInterface? FindKeyboard()
    {
        var found = _devices.Find(VendorId, OlderVendorId);
        foreach (var device in found) if (device.UsagePage is UsagePageV2 or UsagePageV3) return device;
        foreach (var device in found) if (device.FeatureReportLength >= 8) return device;
        return null;
    }

    private int? ReadProfile() => Send(GetProfileIndex, 0, out var data) && data.Length > 0 && data[0] <= 3 ? data[0] : null;

    /// <summary>Sends a command; true when the keyboard took it. <paramref name="data"/> is what it answered, empty when it said nothing in time.</summary>
    private bool Send(byte command, byte argument, out byte[] data)
    {
        data = [];
        if (_keyboard is not { } keyboard) return false;
        bool isV3 = keyboard.UsagePage == UsagePageV3;
        byte[] report = [(byte)(isV3 ? 1 : 0), (byte)(isV3 ? 0xD1 : 0xD0), 0xDA, command, argument, 0, 0, 0];

        // Opened for each command only: Wootility wants the keyboard too. Without the right to read there is no answer.
        using var link = _devices.Open(keyboard.Path, forReading: true);
        if (link == null)
        {
            using var writeOnly = _devices.Open(keyboard.Path, forReading: false);
            return writeOnly?.SetFeature(report) == true;
        }
        if (!link.SetFeature(report)) return false;

        var answer = new byte[Math.Max(keyboard.InputReportLength > 0 ? keyboard.InputReportLength : 257, 65)];
        int length = link.Read(answer, AnswerTimeoutMs);
        // [report id], D0/D1, DA, command, status, length, data…
        int start = answer[0] is 0xD0 or 0xD1 ? 0 : 1;
        if (length >= start + 5 && answer[start + 1] == 0xDA && answer[start + 2] == command && answer[start + 3] == StatusOk)
            data = answer.AsSpan(start + 5, Math.Min(answer[start + 4], length - start - 5)).ToArray();
        return true;
    }

    public static string ModelName(ushort pid) => (pid & 0xFFF0) switch
    {
        0xFF00 when pid == 0xFF01 => "Wooting One",
        0xFF00 when pid == 0xFF02 => "Wooting Two",
        0x1100 => "Wooting One",
        0x1200 => "Wooting Two",
        0x1210 => "Wooting Two Lekker Edition",
        0x1220 => "Wooting Two HE",
        0x1230 or 0x1240 => "Wooting Two HE (ARM)",
        0x1300 => "Wooting 60HE",
        0x1310 => "Wooting 60HE (ARM)",
        0x1320 => "Wooting 60HE+",
        0x1340 => "Wooting 60HE v2",
        0x1400 or 0x1410 => "Wooting UwU / 80HE",
        0x1500 or 0x1510 => "Wooting 80HE / UwU",
        _ => $"Wooting Keyboard (PID: 0x{pid:X4})"
    };
}
