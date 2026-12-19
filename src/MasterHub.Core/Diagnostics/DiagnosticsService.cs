using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

public enum ControlInputKind
{
    Pressed = 0,
    Released = 1,
    Turned = 2,
    Position = 3
}

/// <summary>Something the user did on a module (the "last input" line of the module test). <c>Index</c> starts at 0.</summary>
public readonly record struct ControlInput(MasterHubModuleType Module, int Index, ControlInputKind Kind, int Value = 0);

/// <summary>What the app adds to a report that the hardware layer does not know.</summary>
public sealed record ReportContext(
    string AppVersion, IReadOnlyList<(string Name, string Value)> Settings, IReadOnlyList<string> Plugins);

/// <summary>The hardware journal, the end of the log, the self-checks and the problem report (T-29).</summary>
public interface IDiagnosticsService : IDisposable
{
    DiagnosticsJournal Journal { get; }

    /// <summary>Raised for every press, turn and fader move (on the reading thread).</summary>
    event Action<ControlInput>? Input;

    /// <summary><c>null</c> when the device manager cannot be tested (a stub).</summary>
    IDiagnosticsHardware? Hardware { get; }

    Task<IReadOnlyList<DoctorCheck>> RunChecksAsync();

    /// <summary>The redacted report; runs the self-checks first.</summary>
    Task<string> BuildReportAsync(ReportContext context);

    /// <summary>Starts the periodic performance line.</summary>
    void Start(TimeSpan? perfInterval = null);
}

public sealed class DiagnosticsService : IDiagnosticsService
{
    public static readonly TimeSpan DefaultPerfInterval = TimeSpan.FromMinutes(1);
    private const int LogCapacity = 200;

    private readonly IMasterHubManager _manager;
    private readonly ISystemProbe _probe;
    private readonly object _lock = new();
    private readonly Queue<(DateTime At, string Text)> _log = new();
    private readonly HashSet<string> _serials = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<MasterHubModuleType, bool> _connected = new();
    private Timer? _timer;
    private DeckCounters _last;

    public DiagnosticsService(IMasterHubManager manager, ISystemProbe? probe = null, DiagnosticsJournal? journal = null)
    {
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _probe = probe ?? new SystemProbe();
        Journal = journal ?? new DiagnosticsJournal();
        Hardware = manager as IDiagnosticsHardware;

        _manager.DevicesDiscovered += OnDevices;
        _manager.ModuleUnresponsive += OnUnresponsive;
        _manager.LogMessage += OnManagerLog;
        AppLog.Written += OnAppLog;
        _manager.KeyStateChanged += OnKey;
        _manager.SliderValueChanged += OnSlider;
        _manager.RollerRotated += OnRoller;
        _manager.KnobRotated += OnKnobTurn;
        _manager.KnobPressed += OnKnobPress;
        _manager.DialRotated += OnDialTurn;
        _manager.DialPressed += OnDialPress;
        if (Hardware != null) Hardware.HardwareFault += OnFault;

        foreach (var (at, text) in AppLog.Recent()) Remember(at, text);
        OnDevices(_manager.ConnectedDevices.ToList());   // modules that were found before this service existed
    }

    public DiagnosticsJournal Journal { get; }

    public IDiagnosticsHardware? Hardware { get; }

    public event Action<ControlInput>? Input;

    private static ControlInputKind Press(bool down) => down ? ControlInputKind.Pressed : ControlInputKind.Released;

    private void OnKey(int index, bool down) => Input?.Invoke(new(MasterHubModuleType.KeyDeck15, index, Press(down)));
    private void OnSlider(int index, byte raw, int percent) => Input?.Invoke(new(MasterHubModuleType.Fader5, index, ControlInputKind.Position, percent));
    private void OnRoller(int index, int delta) => Input?.Invoke(new(MasterHubModuleType.RollerDial, index, ControlInputKind.Turned, delta));
    private void OnKnobTurn(int index, int delta) => Input?.Invoke(new(MasterHubModuleType.Knob3, index, ControlInputKind.Turned, delta));
    private void OnKnobPress(int index, bool down) => Input?.Invoke(new(MasterHubModuleType.Knob3, index, Press(down)));
    private void OnDialTurn(int delta) => Input?.Invoke(new(MasterHubModuleType.DialDisplay, 0, ControlInputKind.Turned, delta));
    private void OnDialPress(bool down) => Input?.Invoke(new(MasterHubModuleType.DialDisplay, 0, Press(down)));

    private void OnDevices(List<DeviceInfo> devices)
    {
        var changes = new List<(MasterHubModuleType, JournalKind)>();
        lock (_lock)
        {
            foreach (var device in devices.ToArray())
            {
                if (!string.IsNullOrWhiteSpace(device.SerialNumber)) _serials.Add(device.SerialNumber);
                bool was = _connected.GetValueOrDefault(device.ModuleType);
                if (device.IsConnected == was) continue;
                _connected[device.ModuleType] = device.IsConnected;
                changes.Add((device.ModuleType, device.IsConnected ? JournalKind.Attached : JournalKind.Gone));
            }
        }
        foreach (var (module, kind) in changes) Journal.Add(module, kind);
    }

    private void OnUnresponsive(string moduleName) => Journal.Add(
        moduleName.Contains("Dial", StringComparison.OrdinalIgnoreCase) ? MasterHubModuleType.DialDisplay : MasterHubModuleType.KeyDeck15,
        JournalKind.NotAnswering);

    private void OnFault(MasterHubModuleType module, HardwareFaultKind kind, string detail) =>
        Journal.Add(module, kind == HardwareFaultKind.PictureFailed ? JournalKind.PictureFailed : JournalKind.LightsFailed, detail);

    // the manager's lines carry their own time stamp
    private void OnManagerLog(string line)
    {
        int end = line.StartsWith('[') ? line.IndexOf("] ", StringComparison.Ordinal) : -1;
        Remember(DateTime.Now, end is > 0 and <= 13 ? line[(end + 2)..] : line);
    }

    private void OnAppLog(DateTime at, string text) => Remember(at, text);

    private void Remember(DateTime at, string text)
    {
        lock (_lock)
        {
            _log.Enqueue((at, text));
            while (_log.Count > LogCapacity) _log.Dequeue();
        }
    }

    public Task<IReadOnlyList<DoctorCheck>> RunChecksAsync() => Task.Run(() => SystemChecks.Run(_probe));

    public async Task<string> BuildReportAsync(ReportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var checks = await RunChecksAsync().ConfigureAwait(false);
        var modules = Hardware?.ModuleStatuses ?? [];

        List<(DateTime, string)> log;
        List<string> serials;
        lock (_lock)
        {
            log = _log.ToList();
            serials = _serials.ToList();
        }
        serials.AddRange(modules.Select(m => m.Serial));

        var input = new ReportInput
        {
            AppVersion = context.AppVersion,
            Os = RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture,
            Runtime = RuntimeInformation.FrameworkDescription,
            CreatedUtc = DateTime.UtcNow,
            Modules = modules,
            Checks = checks,
            Settings = context.Settings,
            Plugins = context.Plugins,
            Notes = Journal.Notes(),
            Counters = Journal.Counters(),
            Log = log
        };
        return DiagnosticsReport.Build(input, new ReportRedactor(serials));
    }

    public void Start(TimeSpan? perfInterval = null)
    {
        if (_timer != null || Hardware == null) return;
        var every = perfInterval ?? DefaultPerfInterval;
        _last = Hardware.Counters;
        _timer = new Timer(_ =>
        {
            try
            {
                var now = Hardware.Counters;
                if (DeckPerfLine.Format(_last, now, every) is { } line) AppLog.Write(line);
                _last = now;
            }
            catch
            {
                // the line is a help; it must never disturb the app
            }
        }, null, every, every);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        _manager.DevicesDiscovered -= OnDevices;
        _manager.ModuleUnresponsive -= OnUnresponsive;
        _manager.LogMessage -= OnManagerLog;
        AppLog.Written -= OnAppLog;
        _manager.KeyStateChanged -= OnKey;
        _manager.SliderValueChanged -= OnSlider;
        _manager.RollerRotated -= OnRoller;
        _manager.KnobRotated -= OnKnobTurn;
        _manager.KnobPressed -= OnKnobPress;
        _manager.DialRotated -= OnDialTurn;
        _manager.DialPressed -= OnDialPress;
        if (Hardware != null) Hardware.HardwareFault -= OnFault;
    }
}
