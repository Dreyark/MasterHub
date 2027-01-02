using System.ComponentModel;
using System.Diagnostics;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Models;

namespace MasterHub.Core.Tests;

/// <summary>T-35 #7: a module that does not answer can be restarted by Windows. No test here starts a program or touches a real device.</summary>
public sealed class ModuleRestartTests : IDisposable
{
    private readonly FakeDeck _deck = new();

    public void Dispose() => _deck.Unplug();

    private static DeviceInfo Module(string serial = "ABCD12EF345678901234", ushort vendor = 0x2516, ushort product = 0x01FE) =>
        new() { VendorId = vendor, ProductId = product, SerialNumber = serial, ModuleType = MasterHubModuleType.KeyDeck15 };

    [Fact]
    public void TheCommand_NamesExactlyThisDevice_AndTheFullPathOfTheTool()
    {
        var command = DeviceRestart.Command(Module())!;

        Assert.Equal(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), command.FileName);
        Assert.Equal(new[] { "/restart-device", @"USB\VID_2516&PID_01FE\ABCD12EF345678901234" }, command.ArgumentList);
        Assert.Equal("runas", command.Verb);
        Assert.True(command.UseShellExecute);
    }

    [Theory]
    [InlineData("ABCD1234", 0x046D, 0x01FE)]                // another maker
    [InlineData("ABCD1234", 0x2516, 0)]
    [InlineData("", 0x2516, 0x01FE)]                        // would name every module of this kind
    [InlineData("*", 0x2516, 0x01FE)]
    [InlineData("ABCD 1234", 0x2516, 0x01FE)]
    [InlineData("ABCD1234\n", 0x2516, 0x01FE)]
    [InlineData("ABCD\" /reboot \"", 0x2516, 0x01FE)]
    [InlineData(@"ABCD\..\1234", 0x2516, 0x01FE)]
    public void AnythingElse_IsNeverRestarted(string serial, int vendor, int product)
    {
        bool started = false;
        var device = Module(serial, (ushort)vendor, (ushort)product);

        Assert.Null(DeviceRestart.Command(device));
        Assert.Equal(DeviceRestartOutcome.Failed, DeviceRestart.Run(device, _ => { started = true; return 0; }, _ => { }));
        Assert.False(started);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3010, true)]    // restarted, and Windows would like a restart too
    [InlineData(259, false)]    // no such device
    [InlineData(null, false)]   // it did not end in time
    public void TheExitCode_SaysWhetherItWorked(int? code, bool worked) =>
        Assert.Equal(worked ? DeviceRestartOutcome.Done : DeviceRestartOutcome.Failed, DeviceRestart.Run(Module(), _ => code, _ => { }));

    [Theory]
    [InlineData(1223, true)]
    [InlineData(5, false)]
    public void SayingNoToWindows_IsNotAnError(int error, bool declined)
    {
        var log = new List<string>();
        var outcome = DeviceRestart.Run(Module(), _ => throw new Win32Exception(error), log.Add);

        Assert.Equal(declined ? DeviceRestartOutcome.Declined : DeviceRestartOutcome.Failed, outcome);
        Assert.DoesNotContain("ABCD12EF345678901234", Assert.Single(log));
    }

    private string MakeTheKeysSilent()
    {
        _deck.Keys.Answer = _ => 1;
        _deck.DiscoverAndConnect();
        return Assert.Single(_deck.UnresponsiveModules);
    }

    [Fact]
    public async Task AfterTheRestart_TheModuleIsTakenOverAgain_AtOnce()
    {
        string name = MakeTheKeysSilent();
        var asked = new List<DeviceInfo>();
        _deck.Windows = device =>
        {
            asked.Add(device);
            _deck.SyncConnectedDevices();
            Assert.Equal(1, _deck.Keys.TimesOpened);   // nobody knocks on it while Windows asks for permission
            _deck.Keys.Answer = _ => 0;
            return DeviceRestartOutcome.Done;
        };

        Assert.Equal(ModuleRestartResult.Answers, await _deck.RestartModuleAsync(name));

        Assert.Equal(_deck.Keys.Serial, Assert.Single(asked).SerialNumber);
        Assert.True(_deck.IsKeypadConnected);
        Assert.Empty(_deck.UnresponsiveModules);
        Assert.Equal(ModuleRestartResult.NotNeeded, await _deck.RestartModuleAsync(name));
        Assert.Single(asked);
    }

    [Fact]
    public async Task AModuleThatComesBackLater_IsWaitedFor()
    {
        string name = MakeTheKeysSilent();
        int waits = 0;
        _deck.Windows = _ =>
        {
            _deck.TakeOff(_deck.Keys);
            _deck.Keys.Answer = _ => 0;
            _deck.WhileWaiting = () => { if (++waits == 4) _deck.PutBack(_deck.Keys); };
            return DeviceRestartOutcome.Done;
        };

        Assert.Equal(ModuleRestartResult.Answers, await _deck.RestartModuleAsync(name));
    }

    [Fact]
    public async Task ARestartThatDoesNotHelp_IsTold()
    {
        string name = MakeTheKeysSilent();
        _deck.Windows = _ => DeviceRestartOutcome.Done;

        Assert.Equal(ModuleRestartResult.StillSilent, await _deck.RestartModuleAsync(name));
        Assert.Equal(new[] { name }, _deck.UnresponsiveModules);
        Assert.Equal(2, _deck.Keys.TimesOpened);
    }

    [Theory]
    [InlineData((int)DeviceRestartOutcome.Declined, ModuleRestartResult.Declined)]
    [InlineData((int)DeviceRestartOutcome.Failed, ModuleRestartResult.Failed)]
    public async Task WithoutARestart_TheModuleStaysNamed_AndIsLeftAloneAsBefore(int outcome, ModuleRestartResult expected)
    {
        string name = MakeTheKeysSilent();
        _deck.Windows = _ => (DeviceRestartOutcome)outcome;

        Assert.Equal(expected, await _deck.RestartModuleAsync(name));
        Assert.Equal(new[] { name }, _deck.UnresponsiveModules);
        _deck.SyncConnectedDevices();
        Assert.Equal(1, _deck.Keys.TimesOpened);
    }

    [Fact]
    public async Task OnlyASilentModule_CanBeRestarted_AndNeverByItself()
    {
        int asked = 0;
        _deck.Windows = _ => { asked++; return DeviceRestartOutcome.Done; };
        _deck.DiscoverAndConnect();
        Assert.Equal(ModuleRestartResult.NotNeeded, await _deck.RestartModuleAsync("15-Keypad"));

        string name = MakeTheKeysSilent();
        for (int i = 0; i < 5; i++) _deck.SyncConnectedDevices();
        _deck.PauseDeck();
        Assert.Equal(ModuleRestartResult.NotNeeded, await _deck.RestartModuleAsync(name));

        Assert.Equal(0, asked);
    }

    [Fact]
    public void HeldForARestart_ASilentModuleIsNotAsked_UntilItIsAddedAgain()
    {
        var now = DateTimeOffset.UnixEpoch;
        var silent = new SilentModules(() => now);
        silent.Hold("A");
        Assert.True(silent.MayTry("A"));   // not a silent one
        silent.Add("A", "Dial IPS");
        silent.Hold("a");
        now += TimeSpan.FromDays(1);
        Assert.False(silent.MayTry("A"));
        Assert.Equal("Dial IPS", silent.NameOf("A"));
        Assert.Equal("A", silent.SerialOf("Dial IPS"));

        silent.Add("A", "Dial IPS");
        now += SilentModules.Pause;
        Assert.True(silent.MayTry("A"));
        Assert.Null(silent.SerialOf("15-Keypad"));
    }

    [Fact]
    public void AVirtualModule_IsTakenOffAndPutBack_WithoutWindows()
    {
        using var deck = new VirtualDeck();
        deck.DiscoverAndConnect();

        Assert.Equal(DeviceRestartOutcome.Done, deck.RestartDevice(new DeviceInfo { ModuleType = MasterHubModuleType.DialDisplay }));
        Assert.True(deck.IsDialConnected);
    }
}
