using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Devices;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.UiTests;
using Xunit;

namespace MasterHub.Avalonia.Tests;

/// <summary>T-29: the Diagnostics page and service on a fake deck.</summary>
public class DiagnosticsPageTests
{
    private sealed class FakeDeck : IMasterHubManager, IDiagnosticsHardware
    {
        public HashSet<MasterHubModuleType> Held { get; } = new();
        public List<string> Colours { get; } = new();

        public bool IsKeypadConnected => true;
        public bool IsSliderConnected => true;
        public bool IsRollerConnected => false;
        public bool IsBaseConnected => false;
        public bool IsKnobConnected => false;
        public bool IsDialConnected => false;
        public bool IsStandby => false;
        public byte CurrentBrightness => 100;
        public bool IsPaused => false;
        public IReadOnlyList<string> UnresponsiveModules => [];
        public bool HandBackOnExit { get; set; }
        public void PauseDeck() { }
        public void ResumeDeck() { }
        public List<DeviceInfo> ConnectedDevices { get; } =
            [new() { ModuleType = MasterHubModuleType.KeyDeck15, SerialNumber = "SERIAL123456", IsConnected = true, Name = "Keys" }];
        public IReadOnlyList<bool> CurrentKeyStates => new bool[15];
        public IReadOnlyList<byte> CurrentSliderValues => new byte[5];
        public Func<int, bool, byte[]>? CustomKeyImageProvider { get; set; }
        public DeckOrientation HardwareBaseOrientation => DeckOrientation.Horizontal;
        public DeckRotationAngle EffectiveRotationAngle => DeckRotationAngle.Deg0;
        public DeckRotationMode RotationMode { get; set; }
        public int ManualRotationAngle { get; set; }

        public event Action<int, bool>? KeyStateChanged;
        public event Action<int, byte, int>? SliderValueChanged { add { } remove { } }
        public event Action<int, int>? RollerRotated { add { } remove { } }
        public event Action<int, int>? KnobRotated { add { } remove { } }
        public event Action<int, bool>? KnobPressed { add { } remove { } }
        public event Action<int>? DialRotated { add { } remove { } }
        public event Action<bool>? DialPressed { add { } remove { } }
        public event Action<DeckOrientation>? BaseOrientationChanged { add { } remove { } }
        public event Action<DeckRotationAngle>? EffectiveRotationChanged { add { } remove { } }
        public event Action<string>? LogMessage;
        public event Action<List<DeviceInfo>>? DevicesDiscovered;
        public event Action<bool>? StandbyStateChanged { add { } remove { } }
        public event Action<string>? ModuleUnresponsive { add { } remove { } }
        public event Action<MasterHubModuleType, HardwareFaultKind, string>? HardwareFault;

        public void PressKey(int index) => KeyStateChanged?.Invoke(index, true);
        public void Say(string line) => LogMessage?.Invoke(line);
        public void Fail() => HardwareFault?.Invoke(MasterHubModuleType.KeyDeck15, HardwareFaultKind.PictureFailed, "code 2");
        public void Unplug()
        {
            ConnectedDevices[0].IsConnected = false;
            DevicesDiscovered?.Invoke(ConnectedDevices);
        }

        public IReadOnlyList<ModuleStatus> ModuleStatuses =>
            [new(MasterHubModuleType.KeyDeck15, ConnectedDevices[0].IsConnected, "SERIAL123456"), new(MasterHubModuleType.Fader5, true, "F1")];
        public bool HoldModule(MasterHubModuleType module) { Held.Add(module); return true; }
        public void ReleaseModule(MasterHubModuleType module) => Held.Remove(module);
        public bool IsModuleHeld(MasterHubModuleType module) => Held.Contains(module);
        public int ShowTestColour(MasterHubModuleType module, int index, byte r, byte g, byte b) { Colours.Add($"{index}"); return 0; }
        public IReadOnlyList<ModuleRead> ReadModule(MasterHubModuleType module) => [new ModuleRead("fader positions (0x33)", true, "0 0 0 0 0", 3)];
        public DeckCounters Counters => default;

        public void Start() { }
        public void DiscoverAndConnect() { }
        public void SyncConnectedDevices() { }
        public void EnterStandby() { }
        public void WakeUp() { }
        public void SetBacklight(byte brightness) { }
        public void SetKeypadBrightness(byte brightness) { }
        public void SetLedColor(byte r, byte g, byte b) { }
        public void SetSliderLedColor(int sliderIndex, byte r, byte g, byte b) { }
        public void SetSliderLedBrightness(int sliderIndex, byte brightness) { }
        public void SetBaseLedColor(byte r, byte g, byte b) { }
        public void SetBaseLedBrightness(byte brightness) { }
        public void SetRollerLedColor(int rollerIndex, byte r, byte g, byte b) { }
        public void SetRollerLedBrightness(int rollerIndex, byte brightness) { }
        public void SetKnobLedColor(int knobIndex, byte r, byte g, byte b) { }
        public void SetKnobLedBrightness(int knobIndex, byte brightness) { }
        public void SetKnobLedMode(int knobIndex, KnobLedMode mode) { }
        public void SetBaseLedMode(LedEffect effect) { }
        public void SetSliderLedMode(int sliderIndex, LedEffect effect) { }
        public void SetLedSpeed(byte speed) { }
        public void SetDialBrightness(byte brightness) { }
        public void SetDialColor(byte r, byte g, byte b) { }
        public void SetDialImage(byte[] jpeg) { }
        public Task<bool> SetDialImageAsync(byte[] imageBytes) => Task.FromResult(true);
        public void UpdateKeyDisplay(int keyIndex, bool isPressed) { }
        public void SetKeyImage(int keyIndex, byte[] jpeg) { }
        public void SetPanoramicWallpaper(byte[] jpeg) { }
        public Task<bool> SetPanoramicWallpaperAsync(byte[] imageBytes) => Task.FromResult(true);
        public void InitializeKeypadDisplay() { }
        public void Dispose() { }
    }

    private sealed class Probe : ISystemProbe
    {
        public int VisibleModules() => 2;
        public bool IsPortListening(int port) => false;
        public NodeResolution FindNode() => new(@"C:\node\node.exe", new Version(20, 1, 0), NodeProblem.None, 20);
        public string? FindBrowser() => null;
        public bool HasRtss() => true;
        public bool DpapiRoundTrip() => true;
        public bool AutostartEnabled() => true;
        public bool OfficialAppRunning() => false;
    }

    private static DiagnosticsPageViewModel Page(FakeDeck deck, out DiagnosticsService service)
    {
        service = new DiagnosticsService(deck, new Probe());
        return new DiagnosticsPageViewModel(service, () => new ReportContext("9.9.9", [("Language", "en")], []), work => work());
    }

    [AvaloniaFact]
    public async Task Page_ShowsModulesChecksJournalAndReport()
    {
        var deck = new FakeDeck();
        var page = Page(deck, out var service);
        using var _ = service;

        var keys = page.Modules.Single(m => m.Module == MasterHubModuleType.KeyDeck15);
        Assert.True(keys.ShowTest);
        Assert.Contains("…3456", keys.Status);
        Assert.False(page.Modules.Single(m => m.Module == MasterHubModuleType.DialDisplay).ShowTest);

        await page.ReadModuleAsync(page.Modules.Single(m => m.Module == MasterHubModuleType.Fader5));
        deck.Say("[12:00:00.000] Connecting (SN: SERIAL123456)");
        deck.Fail();
        deck.PressKey(2);
        deck.Unplug();
        await page.RunChecksAsync();
        await page.CreateReportAsync();

        Assert.False(keys.IsConnected);
        Assert.Contains(" 3, ", page.LastInput);
        Assert.Equal(3, page.Events.Count);   // attached, picture failed, gone
        Assert.Equal(8, page.Checks.Count);
        Assert.Contains(page.Checks, c => c.IsWarning && c.HasHint);
        Assert.Contains("App: 9.9.9", page.Report);
        Assert.Contains("PictureFailed (code 2)", page.Report);
        Assert.Contains("Connecting (SN: …3456)", page.Report);
        Assert.DoesNotContain("SERIAL123456", page.Report);

        string png = Shot.Render(new DiagnosticsPageView { DataContext = page }, "diagnostics_page", 1100, 1500);
        Assert.True(File.Exists(png));
        page.Dispose();
    }

    [AvaloniaFact]
    public async Task ATest_HoldsTheModule_AndRepaintsAfterwards()
    {
        var deck = new FakeDeck();
        var page = Page(deck, out var service);
        using var _ = service;
        int repaints = 0;
        page.RepaintDeck = () => repaints++;

        var running = page.TestModuleAsync(page.Modules.Single(m => m.Module == MasterHubModuleType.Fader5));
        Assert.True(page.IsTesting);
        page.StopTest();
        await running;

        Assert.False(page.IsTesting);
        Assert.Empty(deck.Held);
        Assert.Equal(1, repaints);
        Assert.False(string.IsNullOrEmpty(page.TestStatus));
        page.Dispose();
    }

    [AvaloniaFact]
    public void AControlOfAModuleUnderTest_DoesNothingInTheApp()
    {
        var deck = new FakeDeck();
        using var device = new MasterHubDeviceService(deck);
        var presses = new List<int>();
        device.KeyStateChanged += (index, _) => presses.Add(index);

        deck.Held.Add(MasterHubModuleType.KeyDeck15);
        deck.PressKey(3);
        deck.Held.Clear();
        deck.PressKey(4);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([4], presses);
    }
}
