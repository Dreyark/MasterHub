using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using MasterHub.Cli;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>The virtual deck of the test copy (W-13): the real driver on six virtual modules, seen from both sides.</summary>
public sealed class VirtualDeckTests : IDisposable
{
    private readonly VirtualDeck _deck = new();
    private readonly ConcurrentQueue<string> _seen = new();

    public VirtualDeckTests()
    {
        _deck.KeyStateChanged += (key, down) => _seen.Enqueue($"key {key} {(down ? "down" : "up")}");
        _deck.KnobPressed += (knob, down) => _seen.Enqueue($"knob {knob} {(down ? "down" : "up")}");
        _deck.KnobRotated += (knob, delta) => _seen.Enqueue($"knob {knob} {delta:+0;-0}");
        _deck.RollerRotated += (roller, delta) => _seen.Enqueue($"roller {roller} {delta:+0;-0}");
        _deck.DialRotated += delta => _seen.Enqueue($"dial {delta:+0;-0}");
        _deck.DialPressed += down => _seen.Enqueue($"dial {(down ? "down" : "up")}");
        _deck.SliderValueChanged += (fader, _, percent) => { if (percent > 0) _seen.Enqueue($"fader {fader} {percent}"); };
        _deck.DiscoverAndConnect();
        _deck.StartPolling();
    }

    public void Dispose() => _deck.Dispose();

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(40), Slow = TimeSpan.FromMilliseconds(150);

    private void Saw(params string[] what)
    {
        SpinWait.SpinUntil(() => _seen.Count >= what.Length, 5000);
        Assert.Equal(what, _seen);
        _seen.Clear();
    }

    private static byte[] Plain(SKColor color)
    {
        using var bitmap = new SKBitmap(72, 72);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    private void UntilSeen(Func<SKBitmap, bool> looksRight, string otherwise)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            using var picture = SKBitmap.Decode(_deck.Picture());
            if (looksRight(picture)) return;
            if (clock.ElapsedMilliseconds > 5000) Assert.Fail(otherwise);
            Thread.Sleep(20);
        }
    }

    private static bool IsRed(SKColor c) => c.Red > 200 && c.Green < 60 && c.Blue < 60;
    private static bool IsBlue(SKColor c) => c.Blue > 200 && c.Red < 60 && c.Green < 60;

    [Fact]
    public void TheApp_FindsAllSixModules()
    {
        Assert.True(_deck.IsKeypadConnected && _deck.IsDialConnected && _deck.IsKnobConnected && _deck.IsSliderConnected
                    && _deck.IsRollerConnected && _deck.IsBaseConnected);
        Assert.Equal(6, _deck.Modules.Count(m => m.Attached && m.Connected));
        Assert.True(_deck.Modules.Single(m => m.Type == MasterHubModuleType.KeyDeck15).SoftwareMode);
        Assert.All(_deck.ConnectedDevices, d => Assert.StartsWith("VIRTUAL", d.SerialNumber));
    }

    [Theory]
    [InlineData(DeckRotationMode.Manual0)]
    [InlineData(DeckRotationMode.Manual90)]
    [InlineData(DeckRotationMode.Manual180)]
    [InlineData(DeckRotationMode.Manual270)]
    public async Task AKey_IsTheOneThatLiesThere_HoweverTheDeckIsTurned(DeckRotationMode turned)
    {
        _deck.RotationMode = turned;

        Assert.True(await _deck.PressAsync(VirtualButton.Key, 1, Short));
        Saw("key 1 down", "key 1 up");

        _deck.SetKeyImage(0, Plain(SKColors.Red));   // the first key is at the top left of what the person sees
        _deck.SetKeyImage(14, Plain(SKColors.Blue));
        bool upright = turned is DeckRotationMode.Manual90 or DeckRotationMode.Manual270;
        var (width, height) = upright ? (272, 480) : (480, 272);
        UntilSeen(p =>
        {
            var middleOfFirst = p.GetPixel(20 + 40, (p.Height - height) / 2 + 40);
            var middleOfLast = p.GetPixel(20 + width - 40, (p.Height + height) / 2 - 40);
            return IsRed(middleOfFirst) && IsBlue(middleOfLast);
        }, "the pictures are not where the keys are");
    }

    [Fact]
    public async Task KnobsRollersAndDial_TurnAndClick()
    {
        Assert.True(await _deck.TurnAsync(VirtualWheel.Knob, 2, -2, Slow));
        Saw("knob 2 -1", "knob 2 -1");
        Assert.True(await _deck.TurnAsync(VirtualWheel.Roller, 0, 1, Slow));
        Assert.True(await _deck.TurnAsync(VirtualWheel.Roller, 1, -1, Slow));
        Saw("roller 0 +1", "roller 1 -1");
        Assert.True(await _deck.TurnAsync(VirtualWheel.Dial, 0, 1, Slow));
        Saw("dial +1");
        Assert.True(await _deck.PressAsync(VirtualButton.Knob, 1, Short));
        Assert.True(await _deck.PressAsync(VirtualButton.Dial, 0, Short));
        Saw("knob 1 down", "knob 1 up", "dial down", "dial up");
    }

    [Fact]
    public void AFader_GoesWhereItIsPut_AndStaysThere()
    {
        Assert.True(_deck.Slide(3, 60));
        Saw("fader 3 60");
        Thread.Sleep(300);   // the driver also asks the module for the positions
        Assert.Empty(_seen);
        Assert.Equal(new[] { 0, 0, 0, 60, 0 }, _deck.CurrentSliderValues.Select(v => (int)v));
    }

    [Fact]
    public async Task AModuleThatIsTakenOff_IsGone_AndComesBack()
    {
        _deck.Attach(MasterHubModuleType.DialDisplay, false);
        Assert.False(_deck.IsDialConnected);
        Assert.False(await _deck.PressAsync(VirtualButton.Dial, 0, Short));
        Assert.True(_deck.IsKeypadConnected);

        _deck.Attach(MasterHubModuleType.DialDisplay, true);
        Assert.True(_deck.IsDialConnected);
        Assert.True(await _deck.PressAsync(VirtualButton.Dial, 0, Short));
        Saw("dial down", "dial up");
    }

    [Fact]
    public void StandingTheDeckUp_TurnsIt()
    {
        Assert.True(_deck.Tilt(true));
        Assert.True(SpinWait.SpinUntil(() => _deck.EffectiveRotationAngle == DeckRotationAngle.Deg90, 5000));
        Assert.True(_deck.Tilt(false));
        Assert.True(SpinWait.SpinUntil(() => _deck.EffectiveRotationAngle == DeckRotationAngle.Deg0, 5000));
    }

    [Fact]
    public void TheLights_ShowWhatTheAppAskedFor()
    {
        _deck.SetSliderLedColor(1, 0x10, 0x20, 0x30);
        _deck.SetSliderLedBrightness(1, 40);
        VirtualLight Light() => _deck.Modules.Single(m => m.Type == MasterHubModuleType.Fader5).Lights[1];
        Assert.True(SpinWait.SpinUntil(() => Light() == new VirtualLight(1, 0x10, 0x20, 0x30, 40), 5000), Light().ToString());
    }

    [Fact]
    public void Asleep_TheScreenIsBlack_AndTheLightsAreOff()
    {
        _deck.SetKeyImage(0, Plain(SKColors.Red));
        UntilSeen(p => IsRed(p.GetPixel(60, 60)), "the key never got its picture");
        _deck.EnterStandby();
        UntilSeen(p => p.GetPixel(60, 60) is { Red: < 10, Green: < 10, Blue: < 10 }, "the key is still lit");
        Assert.True(SpinWait.SpinUntil(() => _deck.Modules.SelectMany(m => m.Lights).All(l => !l.IsLit), 5000));
        Assert.Equal(0, _deck.Modules.Sum(m => m.BrokenPictures));
    }

    // ── the outside: local API and command line ─────────────────────────────────────────────

    private sealed class NoProtection : ISecretProtectionService
    {
        public string? Protect(string? plain) => plain;
        public string? Unprotect(string? stored) => stored;
        public bool IsProtected(string? value) => false;
    }

    private sealed class App : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_virtual_" + Guid.NewGuid().ToString("N"));
        private readonly LocalApiServer _server;

        public App(VirtualDeck? deck)
        {
            _server = new LocalApiServer(new ProfileService(_dir, new NoProtection()), new NoProtection(), deck,
                options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir }) { VirtualDeck = deck };
            _server.Start();
        }

        public LocalApiClient Connect(string? assistant = null) => new(new ApiConnection(_server.Port, _server.Token), assistant: assistant);

        public async Task<(int Code, string Output, string Error)> Cli(params string[] words)
        {
            // the ordinary connection must not be touched by "virtual"
            var cli = new CliRunner(() => throw new InvalidOperationException("the app in use was asked"), connectTestCopy: () => Connect());
            var (output, error) = (new StringWriter(), new StringWriter());
            int code = await cli.RunAsync(new[] { "virtual" }.Concat(words).ToArray(), output, error);
            return (code, output.ToString(), error.ToString());
        }

        public void Dispose()
        {
            _server.Dispose();
            try { Directory.Delete(_dir, true); } catch { }
        }
    }

    [Fact]
    public async Task TheCommandLine_PressesTurnsSlidesAndLooks()
    {
        using var app = new App(_deck);

        Assert.Equal(0, (await app.Cli("press", "7")).Code);
        Saw("key 6 down", "key 6 up");
        Assert.Equal(0, (await app.Cli("press", "knob2", "--ms", "20")).Code);
        Saw("knob 1 down", "knob 1 up");
        Assert.Equal(0, (await app.Cli("turn", "dial", "-2")).Code);
        Saw("dial -1", "dial -1");
        Assert.Equal(0, (await app.Cli("slide", "5", "80")).Code);
        Saw("fader 4 80");
        Assert.Equal(0, (await app.Cli("off", "knobs")).Code);
        Assert.False(_deck.IsKnobConnected);

        var status = await app.Cli("status");
        Assert.Contains("taken off", status.Output);
        Assert.Contains("at 0 0 0 0 80", status.Output);

        string file = Path.Combine(Path.GetTempPath(), "mh_virtual_" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            Assert.Equal(0, (await app.Cli("screen", file)).Code);
            using var picture = SKBitmap.Decode(file);
            Assert.Equal((780, 312), (picture.Width, picture.Height));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData("press", "16")]
    [InlineData("press", "roller1")]
    [InlineData("press", "7", "--ms", "60000")]
    [InlineData("turn", "7", "1")]
    [InlineData("turn", "knob1", "0")]
    [InlineData("turn", "knob4", "1")]
    [InlineData("slide", "6", "10")]
    [InlineData("slide", "1", "101")]
    [InlineData("off", "screen")]
    [InlineData("jump")]
    [InlineData("press")]
    public async Task AWrongWish_IsRefused_AndNothingMoves(params string[] words)
    {
        using var app = new App(_deck);
        var (code, _, error) = await app.Cli(words);
        Assert.Equal(1, code);
        Assert.NotEmpty(error);
        Assert.Empty(_seen);
        Assert.Equal(6, _deck.Modules.Count(m => m.Connected));
    }

    [Fact]
    public async Task ASleepingDeck_IsReported()
    {
        using var app = new App(_deck);
        _deck.EnterStandby();
        var (code, _, error) = await app.Cli("press", "1");
        Assert.Equal(0, code);
        Assert.Contains("sleeps", error);
        Assert.Empty(_seen);
    }

    [Fact]
    public async Task TheAppInUse_HasNoSuchRoutes_AndAnAssistantCannotPress()
    {
        using (var inUse = new App(null))
        using (var client = inUse.Connect())
            Assert.Equal(404, (await Assert.ThrowsAsync<ApiException>(() => client.PressVirtualAsync(new() { Control = "keys.0" }))).Status);

        using var testCopy = new App(_deck);
        using var assistant = testCopy.Connect("assistant-power");
        Assert.Equal(403, (await Assert.ThrowsAsync<ApiException>(() => assistant.PressVirtualAsync(new() { Control = "keys.0" }))).Status);
        Assert.Equal(6, (await assistant.GetVirtualDeckAsync()).Modules.Count);   // looking is fine
        Assert.Empty(_seen);
    }
}

/// <summary>The switch of the test copy. It has no way back, so it is turned on in a second copy of the library, never in the one the tests use.</summary>
public sealed class TestCopyTests
{
    private static Assembly SecondLibrary() =>
        new AssemblyLoadContext("test copy", isCollectible: true).LoadFromAssemblyPath(typeof(TestCopy).Assembly.Location);

    private static object? Call(Assembly library, string type, string method, params object?[] args) =>
        library.GetType(type, true)!.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args);

    private static T Get<T>(Assembly library, string type, string property) =>
        (T)library.GetType(type, true)!.GetProperty(property, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private const string Switch = "MasterHub.Core.SystemControl.TestCopy", Folder = "MasterHub.Core.SystemControl.AppFolder";
    private const string Usb = "MasterHub.Core.Native.MasterHubUsbTransport";

    [Fact]
    public void TurnedOn_ItHasItsOwnFolderPortsAndChannel_AndUsbIsClosed()
    {
        var library = SecondLibrary();
        Call(library, Switch, "TurnOn");
        Assert.False(TestCopy.IsOn);   // the tests themselves go on in the ordinary app

        Assert.EndsWith(@"\MasterHub Test", Get<string>(library, Folder, "Path"));
        Assert.Equal(Path.Combine(AppFolder.For(testCopy: true), "Languages"),
            Get<string>(library, "MasterHub.Core.Localization.LocalizationService", "UserLanguagesFolder"));
        Assert.Equal(AppFolder.For(testCopy: true), Get<string>(library, "MasterHub.Core.Api.Client.ApiConnection", "DefaultDirectory"));
        Assert.NotEqual(TestCopy.PluginPort, Get<int>(library, Switch, "PluginPort"));
        Assert.NotEqual(TestCopy.ApiPort, Get<int>(library, Switch, "ApiPort"));
        Assert.NotEqual(OpenFileChannel.DefaultName, Get<string>(library, "MasterHub.Core.SystemControl.OpenFileChannel", "DefaultName"));

        // answered before anything is opened: a search of the USB bus would take the handles of the modules
        Assert.Empty((System.Collections.ICollection)Call(library, Usb, "ScanDevices")!);
        Assert.Null(Call(library, Usb, "ConnectDevice", (ushort)0x2516, (ushort)0xFFFF, null));
    }

    [Fact]
    public void TooLate_ItRefuses()
    {
        var library = SecondLibrary();
        Assert.EndsWith(@"\MasterHub", Get<string>(library, Folder, "Path"));
        Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(() => Call(library, Switch, "TurnOn")).InnerException);
    }

    [Theory]
    [InlineData(true, "--test-copy")]
    [InlineData(true, "--minimized", "--TEST-COPY")]
    [InlineData(false, "--test")]
    [InlineData(false)]
    public void ItIsAskedForByName(bool on, params string[] args) => Assert.Equal(on, TestCopy.IsAskedFor(args));

    /// <summary>A file that builds the path itself would write into the folder of the app in use, also from the test copy.</summary>
    [Fact]
    public void OnlyOnePlace_KnowsTheDataFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MasterHub.slnx"))) dir = dir.Parent;
        var guilty = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]") && Path.GetFileName(f) != "TestCopy.cs")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"SpecialFolder\.(Local)?ApplicationData\)[^;]{0,60}""MasterHub"""))
            .Select(Path.GetFileName);
        Assert.Empty(guilty);
    }
}
