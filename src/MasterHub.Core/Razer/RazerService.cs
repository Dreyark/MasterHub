using MasterHub.Core.Native;

namespace MasterHub.Core.Razer;

/// <inheritdoc cref="IRazerService"/>
public sealed class RazerService : IRazerService, IDisposable
{
    internal static readonly int[] DpiStages = [400, 800, 1600, 3200, 6400];
    internal static readonly int[] PollingRates = [125, 500, 1000, 2000, 4000, 8000];

    private readonly IHidDevices _devices;
    private readonly Lock _lock = new();
    private IHidLink? _link;
    private string _path = "";
    private int _dpi = 800;
    private int _pollingRate = 1000;
    private RazerBattery? _battery;

    public RazerService() : this(new WindowsHidDevices()) { }

    internal RazerService(IHidDevices devices) => _devices = devices;

    public string ConnectedDeviceName { get; private set; } = "";

    public bool SetDpi(int dpi)
    {
        dpi = Math.Clamp(dpi, 100, 35000);
        byte high = (byte)(dpi >> 8), low = (byte)dpi;
        lock (_lock)
        {
            if (!Send(RazerProtocol.CreateReport(0x04, 0x05, 0x00, high, low, high, low, 0x00, 0x00))) return false;
            _dpi = dpi;
            return true;
        }
    }

    public bool CycleDpi(int direction)
    {
        lock (_lock)
        {
            ReadDpi();   // the buttons on the mouse change it as well
            int stage = direction > 0 ? Array.Find(DpiStages, s => s > _dpi) : Array.FindLast(DpiStages, s => s < _dpi);
            return SetDpi(stage != 0 ? stage : direction > 0 ? DpiStages[^1] : DpiStages[0]);
        }
    }

    public bool CycleDpiNext()
    {
        lock (_lock)
        {
            ReadDpi();
            int stage = Array.Find(DpiStages, s => s > _dpi);
            return SetDpi(stage != 0 ? stage : DpiStages[0]);
        }
    }

    public bool SetPollingRate(int hz)
    {
        byte modern = RazerProtocol.ModernRate(hz), legacy = RazerProtocol.LegacyRate(hz);
        if (modern == 0) return false;
        lock (_lock)
        {
            // for now, and into the memory of the mouse
            bool done = Send(RazerProtocol.CreateReport(0x00, 0x40, 0x00, modern));
            done |= Send(RazerProtocol.CreateReport(0x00, 0x40, 0x01, modern));
            // An older mouse knows only this command. It ends at 1000 Hz, so a higher rate must not be sent with it.
            if (legacy != 0) done |= Send(RazerProtocol.CreateReport(0x00, 0x05, legacy));
            if (done) _pollingRate = hz;
            return done;
        }
    }

    public bool CyclePollingRate(int direction)
    {
        lock (_lock)
        {
            Connect();   // the first call reads the rate the mouse has
            return SetPollingRate(PollingRates[Math.Clamp(RateIndex() + (direction > 0 ? 1 : -1), 0, PollingRates.Length - 1)]);
        }
    }

    public bool CyclePollingRateNext()
    {
        lock (_lock)
        {
            Connect();
            return SetPollingRate(PollingRates[(RateIndex() + 1) % PollingRates.Length]);
        }
    }

    public RazerBattery? ReadBattery()
    {
        lock (_lock)
        {
            if (Ask(RazerProtocol.CreateReport(0x07, 0x80, 0x00, 0x00)) is not { } level) return _link == null ? null : _battery;
            int percent = (int)Math.Round(level[10] / 255.0 * 100);   // arguments[1], 0 … 255
            if (percent == 0) return _battery;                       // a mouse without a battery
            bool charging = Ask(RazerProtocol.CreateReport(0x07, 0x84, 0x00, 0x00)) is { } state && state[10] == 0x01;
            return _battery = new RazerBattery(percent, charging);
        }
    }

    public void Dispose()
    {
        lock (_lock) Disconnect();
    }

    private int RateIndex()
    {
        int index = Array.FindLastIndex(PollingRates, r => r <= _pollingRate);
        return index < 0 ? 0 : index;
    }

    // ── the mouse ───────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the mouse when it is not open, and reads its state when it is another one than before.</summary>
    private bool Connect()
    {
        if (_link != null) return true;
        if (FindMouse() is not { } mouse || (_link = _devices.Open(mouse.Path, forReading: false)) == null) return false;
        if (mouse.Path == _path) return true;

        _path = mouse.Path;
        _battery = null;
        ConnectedDeviceName = RazerProtocol.ModelName(mouse.ProductId);
        ReadDpi();
        ReadPollingRate();
        return _link != null;
    }

    private void Disconnect()
    {
        _link?.Dispose();
        _link = null;
    }

    /// <summary>The interface that takes the 90-byte reports: the first one of the mouse itself, otherwise any that is long enough.</summary>
    private HidInterface? FindMouse()
    {
        var able = _devices.Find(RazerProtocol.VendorId).Where(d => d.FeatureReportLength >= 90).ToList();
        if (able.Count == 0) return null;
        int main = able.FindIndex(d => d.Path.Contains("&mi_00#", StringComparison.OrdinalIgnoreCase) && !d.Path.Contains("col", StringComparison.OrdinalIgnoreCase));
        return able[Math.Max(main, 0)];
    }

    /// <summary>
    /// Sends a command. False when no mouse took it, or the mouse said that it refuses it. A mouse that says nothing in time counts as reached:
    /// the wireless ones often answer late.
    /// </summary>
    private bool Send(byte[] report) => Transfer(report) && Answer(report) is not
        { Status: RazerProtocol.StatusFailed or RazerProtocol.StatusTimeout or RazerProtocol.StatusNotSupported };

    /// <summary>The answer to a question, or <c>null</c>.</summary>
    private byte[]? Ask(byte[] report) =>
        Transfer(report) && Answer(report) is { Status: RazerProtocol.StatusOk } answer ? answer.Report : null;

    private bool Transfer(byte[] report)
    {
        if (!Connect()) return false;
        if (_link!.SetFeature(report)) return true;

        // unplugged, asleep for long, or changed from cable to wireless (then it is another device): look for it once more
        Disconnect();
        if (Connect() && _link!.SetFeature(report)) return true;
        Disconnect();
        return false;
    }

    private (byte Status, byte[] Report)? Answer(byte[] question)
    {
        for (int attempt = 0; attempt < 5 && _link != null; attempt++)
        {
            Thread.Sleep(3);
            var answer = new byte[RazerProtocol.ReportLength];
            if (_link.GetFeature(answer) && answer[1] > RazerProtocol.StatusBusy && answer[7] == question[7] && answer[8] == question[8])
                return (answer[1], answer);
        }
        return null;
    }

    private void ReadDpi()
    {
        if (Ask(RazerProtocol.CreateReport(0x04, 0x85, 0, 0, 0, 0, 0, 0, 0)) is not { } answer) return;
        int dpi = (answer[10] << 8) | answer[11];
        if (dpi is >= 100 and <= 35000) _dpi = dpi;
    }

    private void ReadPollingRate()
    {
        int hz = 0;
        if (Ask(RazerProtocol.CreateReport(0x00, 0xC0, 0x00)) is { } modern) hz = RazerProtocol.FromModernRate(modern[10]);
        if (hz == 0 && Ask(RazerProtocol.CreateReport(0x00, 0x85, 0x00)) is { } legacy) hz = RazerProtocol.FromLegacyRate(legacy[9]);
        if (hz != 0) _pollingRate = hz;
    }
}
