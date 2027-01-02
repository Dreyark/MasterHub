using System.Collections.Concurrent;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using Microsoft.Win32;

namespace MasterHub.Core.Tests;

/// <summary>One module that can be plugged in and taken off. Every time the driver opens it, a new pipe stands in for it.</summary>
internal sealed class FakeModule(MasterHubModuleType type, ushort productId, ConcurrentQueue<(MasterHubModuleType Module, byte[] Report)> journal)
    : IDisposable
{
    private readonly List<PipeModule> _opened = new();

    public MasterHubModuleType Type => type;
    public string Serial => "FAKE" + productId.ToString("X4");

    /// <summary>What the module answers to a feature write; 0 is "accepted".</summary>
    public Func<byte[], int> Answer { get; set; } = _ => 0;

    /// <summary>What the module says when it is asked (the report is filled in).</summary>
    public Func<byte[], int> Reading { get; set; } = _ => 0;

    /// <summary>Someone else holds the module.</summary>
    public bool Blocked { get; set; }

    public int TimesOpened { get { lock (_opened) return _opened.Count; } }
    public PipeModule Current { get { lock (_opened) return _opened[^1]; } }

    public DeviceInfo Info => new() { ModuleType = type, ProductId = productId, SerialNumber = Serial, Name = type.ToString() };

    public MasterHubDeviceHandle? Open()
    {
        if (Blocked) return null;
        var pipe = new PipeModule(productId);
        pipe.Handle.FeatureSink = report =>
        {
            pipe.Features.Enqueue(report.ToArray());
            journal.Enqueue((type, report.ToArray()));
            return Answer(report);
        };
        pipe.Handle.FeatureSource = report => Reading(report);
        lock (_opened) _opened.Add(pipe);
        return pipe.Handle;
    }

    public void Dispose()
    {
        lock (_opened) _opened.ForEach(pipe => pipe.Dispose());
    }
}

/// <summary>The driver on a whole deck of fake modules. It never looks for a real one, and it does not wait for the modules.</summary>
internal sealed class FakeDeck : MasterHubManager
{
    public ConcurrentQueue<(MasterHubModuleType Module, byte[] Report)> Journal { get; } = new();
    public ConcurrentQueue<int> Waits { get; } = new();
    public List<MasterHubModuleType> OpenedInOrder { get; } = new();
    private readonly List<FakeModule> _all = new();
    private volatile FakeModule[] _plugged = [];

    public FakeModule Keys { get; }
    public FakeModule Dial { get; }
    public FakeModule Base { get; }
    public FakeModule Faders { get; }
    public FakeModule Rollers { get; }
    public FakeModule Knobs { get; }

    /// <summary>Runs in the middle of taking a module over.</summary>
    public Action? WhileWaiting { get; set; }

    public FakeDeck()
    {
        FakeModule Make(MasterHubModuleType type, ushort id)
        {
            var module = new FakeModule(type, id, Journal);
            _all.Add(module);
            return module;
        }
        Keys = Make(MasterHubModuleType.KeyDeck15, 0x01FE);
        Dial = Make(MasterHubModuleType.DialDisplay, 0x0206);
        Faders = Make(MasterHubModuleType.Fader5, 0x0200);
        Rollers = Make(MasterHubModuleType.RollerDial, 0x0204);
        Knobs = Make(MasterHubModuleType.Knob3, 0x0202);
        Base = Make(MasterHubModuleType.BaseStation, 0x01F6);
        Base.Reading = report => { report[2] = 1; return 0; };   // lies flat
        _plugged = _all.ToArray();
    }

    public void TakeOff(FakeModule module) => _plugged = _plugged.Where(m => m != module).ToArray();
    public void PutBack(FakeModule module) => _plugged = [.. _plugged, module];
    public void Only(params FakeModule[] modules) => _plugged = modules;

    internal override List<DeviceInfo> ScanUsbDevices() => _plugged.Select(m => m.Info).ToList();

    internal override MasterHubDeviceHandle? OpenModule(DeviceInfo dev)
    {
        lock (OpenedInOrder) OpenedInOrder.Add(dev.ModuleType);
        return _all.Single(m => m.Serial == dev.SerialNumber).Open();
    }

    internal override void Wait(int milliseconds)
    {
        Waits.Enqueue(milliseconds);
        WhileWaiting?.Invoke();
    }

    /// <summary>What Windows does when it is asked to restart a module. Nothing here ever reaches the real Windows.</summary>
    public Func<DeviceInfo, DeviceRestartOutcome> Windows { get; set; } = _ => DeviceRestartOutcome.Failed;
    internal override DeviceRestartOutcome RestartDevice(DeviceInfo device) => Windows(device);

    /// <summary>The time a colour stays on a pressed key; a test ends it when it wants.</summary>
    public Func<Task> Flash { get; set; } = () => Task.CompletedTask;
    internal override Task FlashPause() => Flash();

    public void Unplug()
    {
        Dispose();
        _all.ForEach(m => m.Dispose());
    }
}

/// <summary>Taking the deck over, losing and finding modules, sleep, and handing it back: the whole driver on modules made of pipes.</summary>
public sealed class DeckConnectionTests : IDisposable
{
    private readonly FakeDeck _deck = new();

    public void Dispose() => _deck.Unplug();

    private static readonly byte[] KeysToSoftware = ReportBuilders.SetSoftwareMode(true);
    private static readonly byte[] KeysToHardware = ReportBuilders.SetSoftwareMode(false);
    private static readonly byte[] DialToHardware = ReportBuilders.SetDialSoftwareMode(false);
    private static bool IsKeyBacklight(byte[] r) => r[0] == 0x03 && r[1] == 0x34;
    private static bool IsDialBacklight(byte[] r) => r[0] == 0x03 && r[1] == 0x44;
    private static bool IsKeyFill(byte[] r) => r[0] == 0x03 && r[1] == 0x36;
    private static bool IsPicture(byte[] r) => r.Length == ReportBuilders.PictureReportLength;

    private static void Until(Func<bool> done, string what) => Assert.True(SpinWait.SpinUntil(done, 5000), what);

    // ── connecting ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Connecting_TakesEveryModule_TheBaseFirst()
    {
        List<DeviceInfo> found = new();
        _deck.DevicesDiscovered += list => found = list;

        _deck.DiscoverAndConnect();

        Assert.Equal(MasterHubModuleType.BaseStation, _deck.OpenedInOrder[0]);   // it powers the others
        Assert.Equal(6, _deck.OpenedInOrder.Distinct().Count());
        Assert.Equal(6, _deck.OpenedInOrder.Count);
        Assert.True(_deck.IsKeypadConnected && _deck.IsDialConnected && _deck.IsBaseConnected);
        Assert.True(_deck.IsSliderConnected && _deck.IsRollerConnected && _deck.IsKnobConnected);
        Assert.Equal(6, found.Count(d => d.IsConnected));
        Assert.Empty(_deck.UnresponsiveModules);
    }

    [Fact]
    public void TheKeys_GoToSoftwareModeTwice_AndAreBlackBeforeTheyLightUp()
    {
        _deck.Only(_deck.Keys);
        _deck.DiscoverAndConnect();

        var sent = _deck.Keys.Current.Features.ToList();
        Assert.Equal(KeysToSoftware, sent[0]);
        Assert.Equal(KeysToSoftware, sent[1]);
        int fill = sent.FindIndex(IsKeyFill), light = sent.FindIndex(IsKeyBacklight);
        Assert.True(fill > 1 && light > fill, $"fill at {fill}, backlight at {light}");
        Assert.Equal(new[] { SoftwareModeHandshake.SettleMs, SoftwareModeHandshake.SecondSettleMs }, _deck.Waits.ToArray());
    }

    [Fact]
    public void TheFadersAndTheBase_TellWhereTheyStand()
    {
        _deck.Faders.Reading = report => { new byte[] { 10, 20, 30, 40, 50 }.CopyTo(report, 2); return 0; };
        _deck.Base.Reading = report => { report[2] = 0; return 0; };   // stands upright
        var faders = new Dictionary<int, int>();
        _deck.SliderValueChanged += (i, _, percent) => faders[i] = percent;

        _deck.DiscoverAndConnect();

        Assert.Equal(new[] { 10, 20, 30, 40, 50 }, faders.OrderBy(f => f.Key).Select(f => f.Value));
        Assert.Equal(DeckOrientation.Vertical, _deck.HardwareBaseOrientation);
    }

    [Fact]
    public void TheKeysAndTheDial_AreNeverAskedForAFeature()
    {
        int asked = 0;
        _deck.Keys.Reading = _deck.Dial.Reading = _ => { asked++; return 0; };   // a read outside software mode hangs the module

        _deck.DiscoverAndConnect();
        _deck.EnterStandby();
        _deck.WakeUp();

        Assert.Equal(0, asked);
    }

    [Fact]
    public void AModuleThatSomeoneElseHolds_DoesNotStopTheOthers()
    {
        _deck.Keys.Blocked = true;
        _deck.DiscoverAndConnect();

        Assert.False(_deck.IsKeypadConnected);
        Assert.True(_deck.IsDialConnected);
        Assert.False(_deck.ConnectedDevices.Single(d => d.ModuleType == MasterHubModuleType.KeyDeck15).IsConnected);

        _deck.Keys.Blocked = false;
        _deck.SyncConnectedDevices();
        Assert.True(_deck.IsKeypadConnected);
    }

    // ── a module that does not answer ───────────────────────────────────────────────────────

    [Fact]
    public void ASilentModule_IsAskedThreeTimes_Reported_AndLeftAlone_UntilItIsTakenOff()
    {
        _deck.Keys.Answer = _ => 1;
        var reported = new List<string>();
        _deck.ModuleUnresponsive += reported.Add;

        _deck.DiscoverAndConnect();

        Assert.Equal(SoftwareModeHandshake.MaxAttempts, _deck.Keys.Current.Features.Count(r => r.SequenceEqual(KeysToSoftware)));
        Assert.DoesNotContain(_deck.Keys.Current.Features, r => IsKeyBacklight(r) || IsKeyFill(r));
        Assert.Equal(KeysToHardware, _deck.Keys.Current.Features.Last());
        Assert.Single(reported);
        Assert.Equal(reported, _deck.UnresponsiveModules);
        Assert.False(_deck.IsKeypadConnected);
        Assert.True(_deck.IsDialConnected);

        _deck.SyncConnectedDevices();   // the search every two seconds does not knock again
        Assert.Equal(1, _deck.Keys.TimesOpened);

        _deck.TakeOff(_deck.Keys);
        _deck.SyncConnectedDevices();
        Assert.Empty(_deck.UnresponsiveModules);

        _deck.Keys.Answer = _ => 0;
        _deck.PutBack(_deck.Keys);
        _deck.SyncConnectedDevices();
        Assert.True(_deck.IsKeypadConnected);
        Assert.Equal(2, _deck.Keys.TimesOpened);
        Assert.Single(reported);
    }

    [Fact]
    public void AModuleThatAnswersTheSecondTime_IsConnected()
    {
        int refused = 0;
        _deck.Dial.Answer = _ => refused++ == 0 ? 1 : 0;

        _deck.DiscoverAndConnect();

        Assert.True(_deck.IsDialConnected);
        Assert.Empty(_deck.UnresponsiveModules);
        Assert.Contains(SoftwareModeHandshake.RetryPauseMs, _deck.Waits);
    }

    // ── modules taken off and put back ──────────────────────────────────────────────────────

    [Fact]
    public void KeysThatAreTakenOffWhileOneIsHeld_LetItGo()
    {
        var events = new ConcurrentQueue<(int Key, bool Down)>();
        _deck.KeyStateChanged += (key, down) => events.Enqueue((key, down));
        _deck.DiscoverAndConnect();
        _deck.StartPolling();
        _deck.Keys.Current.Keys(4);
        Until(() => events.Count == 1, "the key never came");

        _deck.TakeOff(_deck.Keys);
        _deck.SyncConnectedDevices();   // the search notices it before the reader does

        Assert.False(_deck.IsKeypadConnected);
        Until(() => events.Count == 2, "the held key was never let go");
        Assert.Equal((4, false), events.Last());
    }

    [Fact]
    public void ModulesThatComeBack_GetTheBrightnessTheUserSet()
    {
        _deck.DiscoverAndConnect();
        _deck.SetBacklight(80);
        _deck.SetKeypadBrightness(30);
        _deck.SetDialBrightness(40);

        foreach (var module in new[] { _deck.Keys, _deck.Dial })
        {
            _deck.TakeOff(module);
            _deck.SyncConnectedDevices();
            _deck.PutBack(module);
            _deck.SyncConnectedDevices();
        }

        Assert.Equal(2, _deck.Keys.TimesOpened);
        Assert.Equal(30, _deck.Keys.Current.Features.Last(IsKeyBacklight)[2]);
        Assert.Equal(40, _deck.Dial.Current.Features.Last(IsDialBacklight)[2]);
    }

    [Fact]
    public void AModuleThatComesBack_GetsTheColourItHadBefore()
    {
        static bool IsColour(byte[] r) => r.AsSpan().IndexOf(new byte[] { 201, 102, 33 }) >= 0;
        _deck.DiscoverAndConnect();
        _deck.SetLedColor(201, 102, 33);
        Until(() => _deck.Faders.Current.Writes.Any(IsColour), "the faders never got their colour");

        _deck.TakeOff(_deck.Faders);
        _deck.SyncConnectedDevices();
        _deck.PutBack(_deck.Faders);
        _deck.DevicesDiscovered += _ => _deck.SetLedColor(201, 102, 33);   // the app sends the colours of the profile again
        _deck.SyncConnectedDevices();

        Assert.Equal(2, _deck.Faders.TimesOpened);
        Until(() => _deck.Faders.Current.Writes.Any(IsColour), "the faders stayed without a colour");
    }

    [Fact]
    public void AModulePutOnASleepingDeck_StaysDark()
    {
        _deck.TakeOff(_deck.Keys);
        _deck.DiscoverAndConnect();
        _deck.SetBacklight(80);
        _deck.OnSessionSwitch(SessionSwitchReason.SessionLock);

        _deck.PutBack(_deck.Keys);
        _deck.SyncConnectedDevices();

        Assert.All(_deck.Keys.Current.Features.Where(IsKeyBacklight), r => Assert.Equal(1, r[2]));
        Assert.True(_deck.IsStandby);

        _deck.OnSessionSwitch(SessionSwitchReason.SessionUnlock);
        Assert.Equal(80, _deck.Keys.Current.Features.Last(IsKeyBacklight)[2]);
    }

    // ── handing back ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheModules_AreHandedBackKeysFirst_AndTheDialLast()
    {
        _deck.DiscoverAndConnect();
        _deck.PauseDeck();

        var last = _deck.Journal.TakeLast(2).ToList();
        Assert.Equal((MasterHubModuleType.KeyDeck15, MasterHubModuleType.DialDisplay), (last[0].Module, last[1].Module));
        Assert.Equal(KeysToHardware, last[0].Report);
        Assert.Equal(DialToHardware, last[1].Report);
    }

    [Fact]
    public async Task PicturesSentWhileTheDeckIsGivenAway_EndBeforeTheHandBack()
    {
        _deck.DiscoverAndConnect();
        var keys = _deck.Keys.Current;
        var dial = _deck.Dial.Current;
        using var stop = new CancellationTokenSource();
        var drawing = Task.Run(() =>
        {
            for (int n = 0; !stop.IsCancellationRequested; n++)
            {
                var picture = new byte[3000 + n % 7];
                picture[0] = (byte)n;
                _deck.SetKeyImage(n % 15, picture);
                _deck.SetDialImage(picture);
            }
        });
        Until(() => keys.Writes.Count(IsPicture) > 40 && dial.Writes.Count(IsPicture) > 40, "no pictures came");

        _deck.PauseDeck();
        // The pipes are read by another thread, which can be behind on a busy PC: wait until it has read everything.
        // A deck that is still drawn on never gets there, because the drawing goes on until the end of the test.
        int keyReports = -1, dialReports = -1;
        for (int i = 0; i < 50 && (keyReports, dialReports) != (keys.Writes.Count, dial.Writes.Count); i++)
        {
            (keyReports, dialReports) = (keys.Writes.Count, dial.Writes.Count);
            await Task.Delay(100);
        }
        stop.Cancel();
        await drawing;

        Assert.Equal((keyReports, dialReports), (keys.Writes.Count, dial.Writes.Count));   // the app still draws, nothing is sent
        Assert.Equal(KeysToHardware, keys.Features.Last());
        Assert.Equal(DialToHardware, dial.Features.Last());
        Assert.True(EndsWithAWholePicture(keys.Writes), "a key picture was cut by the hand-back");
        Assert.True(EndsWithAWholePicture(dial.Writes), "a dial picture was cut by the hand-back");
    }

    private static bool EndsWithAWholePicture(IEnumerable<byte[]> writes) => writes.Last(IsPicture) is var last && last[7] == 1;

    [Fact]
    public void AfterAPause_TheDeckIsTakenBackAsAWhole()
    {
        _deck.DiscoverAndConnect();
        _deck.SetKeypadBrightness(60);
        _deck.PauseDeck();
        _deck.ResumeDeck();

        Assert.True(_deck.IsKeypadConnected && _deck.IsDialConnected && _deck.IsBaseConnected);
        Assert.Equal(2, _deck.Keys.TimesOpened);
        Assert.Equal(KeysToSoftware, _deck.Keys.Current.Features.First());
        Assert.Equal(60, _deck.Keys.Current.Features.Last(IsKeyBacklight)[2]);
    }

    [Fact]
    public async Task ClosingTheAppWhileAModuleIsTakenOver_StillHandsItBack()
    {
        using var middle = new ManualResetEventSlim();
        _deck.Only(_deck.Keys, _deck.Dial);
        _deck.WhileWaiting = () => { middle.Set(); Thread.Sleep(100); };
        var search = Task.Run(_deck.SyncConnectedDevices);
        Assert.True(middle.Wait(5000));

        _deck.Dispose();
        await search;

        Assert.Equal(KeysToHardware, _deck.Keys.Current.Features.Last());
        Assert.False(_deck.IsKeypadConnected || _deck.IsDialConnected);
        Assert.Equal(0, _deck.Dial.TimesOpened);   // the search ends with the module it was at
    }

    // ── Windows goes to sleep and wakes up ──────────────────────────────────────────────────

    [Fact]
    public void WhileWindowsFallsAsleep_TheSearchDoesNotTakeTheModulesBack()
    {
        _deck.DiscoverAndConnect();
        _deck.OnPowerModeChanged(PowerModes.Suspend);
        Assert.False(_deck.IsKeypadConnected);

        _deck.SyncConnectedDevices();   // Windows gives the apps a moment, and the search runs every two seconds

        Assert.Equal(1, _deck.Keys.TimesOpened);
        Assert.Equal(KeysToHardware, _deck.Keys.Current.Features.Last());

        _deck.OnPowerModeChanged(PowerModes.Resume);
        Until(() => !_deck.IsStandby && _deck.IsKeypadConnected && _deck.IsDialConnected, "the deck did not come back");
        Assert.Equal(2, _deck.Keys.TimesOpened);
    }

    [Fact]
    public void AShutdownThatWasCalledOff_BringsTheDeckBack()
    {
        var standby = new List<bool>();
        _deck.DiscoverAndConnect();
        _deck.StandbyStateChanged += standby.Add;
        _deck.OnSessionEnding();

        _deck.SyncConnectedDevices();   // Windows may still be closing programs
        Assert.False(_deck.IsKeypadConnected);

        _deck.LeaveModulesAlone(TimeSpan.Zero);   // the minute is over and the app is still here
        _deck.SyncConnectedDevices();

        Assert.True(_deck.IsKeypadConnected && _deck.IsDialConnected);
        Assert.False(_deck.IsStandby);
        Assert.True(standby[0]);
        Assert.False(standby[^1]);   // the app draws everything again

        _deck.SyncConnectedDevices();
        Assert.Equal(2, _deck.Keys.TimesOpened);   // taken back once
    }

    [Fact]
    public void AShutdownThatWasCalledOffOnALockedPc_LeavesTheDeckDark()
    {
        _deck.DiscoverAndConnect();
        _deck.OnSessionSwitch(SessionSwitchReason.SessionLock);
        _deck.OnSessionEnding();
        _deck.LeaveModulesAlone(TimeSpan.Zero);
        _deck.SyncConnectedDevices();

        Assert.True(_deck.IsStandby);
        _deck.OnSessionSwitch(SessionSwitchReason.SessionUnlock);
        Assert.False(_deck.IsStandby);
        Assert.True(_deck.IsKeypadConnected);
    }

    [Fact]
    public async Task TheSearchAndAWakeUpAtTheSameTime_OpenEachModuleOnce()
    {
        using var second = new ManualResetEventSlim();
        Task? wakeUp = null;
        int started = 0;
        _deck.WhileWaiting = () =>
        {
            if (Interlocked.Exchange(ref started, 1) != 0) return;
            wakeUp = Task.Run(() => { second.Set(); _deck.DiscoverAndConnect(); });
            second.Wait(5000);
            Thread.Sleep(150);
        };

        _deck.SyncConnectedDevices();
        await wakeUp!;

        Assert.True(_deck.IsKeypadConnected && _deck.IsDialConnected);
        foreach (var module in new[] { _deck.Keys, _deck.Dial })
        {
            // the first take-over ended before the second one began: software mode, ..., handed back, software mode, ...
            var modes = _deck.Journal.Where(j => j.Module == module.Type && j.Report[1] is 0x3A or 0x49).Select(j => j.Report[2]).ToList();
            int back = modes.IndexOf(0);
            Assert.True(back >= 2, string.Join(",", modes));
            Assert.DoesNotContain((byte)0, modes.Skip(back + 1));
        }
    }
}
