using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using MasterHub.Core.Devices;
using MasterHub.Core.Models;
using MasterHub.Core.Native;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>A module of the deck made of a pipe: the real driver code reads its reports and writes to it, no hardware is touched.</summary>
internal sealed class PipeModule : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    private readonly NamedPipeServerStream _server;
    private readonly CancellationTokenSource _stop = new();

    public MasterHubDeviceHandle Handle { get; }
    public ConcurrentQueue<byte[]> Features { get; } = new();
    public ConcurrentQueue<byte[]> Writes { get; } = new();
    private int _received;

    public PipeModule(ushort productId)
    {
        string name = "mh_test_" + Guid.NewGuid().ToString("N");
        _server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous, 1 << 16, 1 << 20);
        // like the driver opens a module: File.OpenHandle would tie the handle to .NET's own completion port
        var client = CreateFile(@"\\.\pipe\" + name, 0xC0000000, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        Assert.False(client.IsInvalid, "the pipe did not open");
        _server.WaitForConnection();

        Handle = new MasterHubDeviceHandle(client, 0x2516, productId, "TEST", name)
        {
            FeatureSink = report => { Features.Enqueue(report.ToArray()); return 0; }
        };
        Handle.ReportReceived += _ => Interlocked.Increment(ref _received);
        _ = Task.Run(ReadWritesAsync);
    }

    private async Task ReadWritesAsync()
    {
        var buffer = new byte[512];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int length = await _server.ReadAsync(buffer, _stop.Token);
                if (length == 0) return;
                Writes.Enqueue(buffer.AsSpan(0, length).ToArray());
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    /// <summary>The module reports something; returns when the driver's reader has it.</summary>
    public void Report(params byte[] report)
    {
        int before = Volatile.Read(ref _received);
        var full = new byte[64];
        report.CopyTo(full, 0);
        _server.Write(full);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _received) > before, 5000), "the reader never got the report");
    }

    /// <summary>The report of the key module with the given keys (physical places) down.</summary>
    public void Keys(params int[] down)
    {
        var report = new byte[64];
        report[0] = 0x01;
        foreach (int key in down) report[6 + key] = 1;
        Report(report);
    }

    public void Clear()
    {
        Features.Clear();
        Writes.Clear();
    }

    public void Dispose()
    {
        _stop.Cancel();
        Handle.Dispose();
        _server.Dispose();
    }
}

/// <summary>The driver on modules made of pipes. It never looks for a real deck.</summary>
internal sealed class OfflineManager : MasterHubManager
{
    public int Scans { get; private set; }

    internal override List<DeviceInfo> ScanUsbDevices()
    {
        if (++Scans > 5) throw new InvalidOperationException("the search for modules calls itself");
        return new List<DeviceInfo>();
    }

    public void Plug(string field, PipeModule module) =>
        typeof(MasterHubManager).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, module.Handle);
}

public sealed class DeckStandbyTests : IDisposable
{
    private readonly OfflineManager _deck = new();
    private readonly PipeModule _keys = new(0x01FE);
    private readonly PipeModule _dial = new(0x0206);
    private readonly PipeModule _base = new(0x01F6);
    private readonly ConcurrentQueue<(int Key, bool Down)> _events = new();

    public DeckStandbyTests()
    {
        _deck.Plug("_hKeypad", _keys);
        _deck.Plug("_hDial", _dial);
        _deck.Plug("_hBase", _base);
        _deck.KeyStateChanged += (key, down) => _events.Enqueue((key, down));
    }

    public void Dispose()
    {
        _deck.Dispose();
        _keys.Dispose();
        _dial.Dispose();
        _base.Dispose();
    }

    private void WaitForEvents(int count) =>
        Assert.True(SpinWait.SpinUntil(() => _events.Count >= count, 5000), $"only {_events.Count} of {count} key events came");

    // ── locked PC (CR-04) ───────────────────────────────────────────────────────────────────

    [Fact]
    public void KeysPressedWhileThePcIsLocked_DoNotRunAfterUnlocking()
    {
        _deck.StartPolling();
        _deck.OnSessionSwitch(SessionSwitchReason.SessionLock);
        _keys.Keys(3);
        _keys.Keys();
        _keys.Keys(4);
        _keys.Keys();

        _deck.OnSessionSwitch(SessionSwitchReason.SessionUnlock);
        _keys.Keys(7);   // the first real press after the unlock

        WaitForEvents(1);
        Assert.Equal(new[] { (7, true) }, _events.ToArray());
    }

    [Fact]
    public void AKeyThatIsHeldWhenTheDeckFallsAsleep_IsReleased_AndWorksAgainAfterwards()
    {
        _deck.StartPolling();
        _keys.Keys(2);
        WaitForEvents(1);

        _deck.EnterStandby();
        Assert.Equal(new[] { (2, true), (2, false) }, _events.ToArray());

        _keys.Keys();   // let go while the deck sleeps
        _deck.WakeUp();
        _keys.Keys(2);
        WaitForEvents(3);
        Assert.Equal((2, true), _events.Last());
    }

    [Fact]
    public void AfterAResume_TheDeckStaysAsleepUntilWindowsIsUnlocked()
    {
        var states = new List<bool>();
        _deck.OnSessionSwitch(SessionSwitchReason.SessionLock);
        _deck.StandbyStateChanged += states.Add;

        _deck.DiscoverAndConnect();   // what a resume does

        Assert.True(_deck.IsStandby);
        Assert.DoesNotContain(false, states);

        _deck.OnSessionSwitch(SessionSwitchReason.SessionUnlock);
        Assert.False(_deck.IsStandby);
        Assert.False(states.Last());
    }

    [Fact]
    public void WithoutAnyModule_TheSearchEnds()
    {
        using var empty = new OfflineManager();
        empty.DiscoverAndConnect();
        empty.WakeUp();

        Assert.Equal(2, empty.Scans);
        Assert.False(empty.IsStandby);
    }

    // ── a sleeping deck stays dark (CR-10) ──────────────────────────────────────────────────

    private static bool IsKeyBacklight(byte[] r) => r[0] == 0x03 && r[1] == 0x34;
    private static bool IsDialBacklight(byte[] r) => r[0] == 0x03 && r[1] == 0x44;

    [Fact]
    public void NothingTheAppSends_LightsASleepingDeck_AndTheWakeUpUsesTheLastBrightness()
    {
        _deck.EnterStandby();
        Assert.Equal(1, _keys.Features.Last(IsKeyBacklight)[2]);   // never 0: that locks the module
        // the pipe is read by another thread: the five reports that darken the base must be in before the list is emptied
        Assert.True(SpinWait.SpinUntil(() => _base.Writes.Count >= 5, 5000), $"{_base.Writes.Count} reports to the base");
        Thread.Sleep(50);
        foreach (var module in new[] { _keys, _dial, _base }) module.Clear();

        _deck.SetBacklight(80);
        _deck.SetKeypadBrightness(70);
        _deck.SetDialBrightness(60);
        _deck.SetDialColor(255, 0, 0);
        _deck.SetBaseLedColor(255, 0, 0);
        _deck.SetBaseLedMode(LedEffect.Rainbow);
        Thread.Sleep(200);   // the lights have a thread of their own

        Assert.All(new[] { _keys, _dial, _base }, module => Assert.Empty(module.Features.Concat(module.Writes)));

        _deck.WakeUp();
        Assert.Equal(70, _keys.Features.Last(IsKeyBacklight)[2]);
        Assert.Equal(60, _dial.Features.Last(IsDialBacklight)[2]);
        Assert.Equal(80, _deck.CurrentBrightness);
    }

    [Fact]
    public void AnAwakeDeck_TakesBrightnessAndColour()
    {
        _deck.SetKeypadBrightness(0);
        _deck.SetDialColor(1, 2, 3);
        _deck.SetBaseLedColor(9, 8, 7);

        Assert.Equal(1, _keys.Features.Last(IsKeyBacklight)[2]);
        Assert.Contains(_dial.Features, r => r[1] == 0x46);
        Assert.True(SpinWait.SpinUntil(() => _base.Writes.Count >= 2, 5000));
    }

    // ── a paused deck (T-34 #19) ────────────────────────────────────────────────────────────

    [Fact]
    public void APausedDeck_IsHandedBack_AndNothingTakesItAgain_UntilItIsResumed()
    {
        _deck.StartPolling();
        _keys.Keys(2);
        WaitForEvents(1);
        var software = ReportBuilders.SetSoftwareMode(false);

        _deck.PauseDeck();

        Assert.Equal((2, false), _events.Last());   // a held key is let go
        Assert.True(_deck.IsPaused);
        Assert.True(_deck.IsStandby);
        Assert.False(_deck.IsKeypadConnected);
        Assert.False(_deck.IsDialConnected);
        Assert.Equal(software, _keys.Features.Last());   // the very last thing the module hears
        Assert.Equal(100, _keys.Features.Last(IsKeyBacklight)[2]);   // its own picture is not left at the lowest backlight

        _deck.OnSessionSwitch(SessionSwitchReason.SessionLock);
        _deck.OnSessionSwitch(SessionSwitchReason.SessionUnlock);
        _deck.DiscoverAndConnect();   // a resume from sleep
        _deck.SyncConnectedDevices();   // the search every two seconds
        Assert.Equal(0, _deck.Scans);
        Assert.True(_deck.IsStandby);

        _deck.ResumeDeck();
        Assert.False(_deck.IsPaused);
        Assert.False(_deck.IsStandby);
        Assert.Equal(1, _deck.Scans);
    }

    [Fact]
    public void ClosingTheApp_LeavesTheDecksOwnPictureVisible_OnlyWhenAsked()
    {
        _deck.HandBackOnExit = true;
        _deck.SetKeypadBrightness(70);
        _deck.Dispose();

        Assert.Equal(70, _keys.Features.Last(IsKeyBacklight)[2]);
        Assert.Equal(ReportBuilders.SetSoftwareMode(false), _keys.Features.Last());
        Assert.Equal(ReportBuilders.SetDialSoftwareMode(false), _dial.Features.Last());
    }

    // ── a turned deck (CR-08, CR-13) ────────────────────────────────────────────────────────

    [Fact]
    public void TurningTheDeck_DoesNotBlankTheKeys()
    {
        var turned = new List<DeckRotationAngle>();
        _deck.EffectiveRotationChanged += turned.Add;

        _deck.RotationMode = DeckRotationMode.Manual90;
        Thread.Sleep(150);

        Assert.Equal(new[] { DeckRotationAngle.Deg90 }, turned);
        Assert.Empty(_keys.Writes);
        Assert.Empty(_keys.Features);
    }

    [Fact]
    public void AKeyThatIsHeldWhileTheDeckIsTurned_IsReleasedAsTheKeyThatWasPressed()
    {
        _deck.StartPolling();
        _keys.Keys(0);
        WaitForEvents(1);

        _deck.RotationMode = DeckRotationMode.Manual180;
        _keys.Keys();
        _keys.Keys(14);   // the same place in the hand: key 1 of the turned deck
        WaitForEvents(3);

        Assert.Equal(new[] { (0, true), (0, false), (0, true) }, _events.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void EveryKey_IsFoundAgainWhereItsPictureWent(int angle)
    {
        var places = Enumerable.Range(0, 15).Select(key => KeyOrientationHelper.LogicalToPhysicalIndex(key, angle)).ToList();

        Assert.Equal(15, places.Distinct().Count());
        for (int key = 0; key < 15; key++) Assert.Equal(key, KeyOrientationHelper.PhysicalToLogicalIndex(places[key], angle));
    }

    /// <summary>
    /// The wallpaper and the single keys have to agree on a turned deck: the piece of the panel at the place of a key is the piece of the
    /// wallpaper the user sees there, turned like that key's own picture.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void OnATurnedDeck_TheWallpaperPieceOfAKey_LiesWhereTheKeyIs_AndStandsUpright(int angle)
    {
        bool portrait = KeyOrientationHelper.IsPortrait(angle);
        var (width, height) = ButtonImageRenderer.PanelViewSize(portrait);
        using var view = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(view))
        {
            for (int key = 0; key < 15; key++)
            {
                var (x, y) = PanoramaDeck.KeyOrigin(key, portrait);
                using var body = new SKPaint { Color = new SKColor((byte)(key * 16), 0, 200) };
                using var top = new SKPaint { Color = new SKColor(0, 255, 0) };
                canvas.DrawRect(x, y, 72, 72, body);
                canvas.DrawRect(x, y, 72, 20, top);   // the upper edge of the key as the user sees it
            }
        }
        using var image = SKImage.FromBitmap(view);
        using var data = JpegEncoding.Encode(image, 100);

        using var panel = SKBitmap.Decode(ButtonImageRenderer.RotatePanoramicJpeg(data.ToArray(), angle));

        Assert.Equal((480, 272), (panel.Width, panel.Height));
        for (int key = 0; key < 15; key++)
        {
            var (px, py) = PanoramaDeck.KeyOrigin(KeyOrientationHelper.LogicalToPhysicalIndex(key, angle));
            Assert.InRange(panel.GetPixel(px + 36, py + 36).Red, key * 16 - 8, key * 16 + 8);

            // where RotateJpeg puts the upper edge of a single key's picture
            var (ex, ey) = angle switch { 90 => (62, 36), 180 => (36, 62), 270 => (10, 36), _ => (36, 10) };
            var edge = panel.GetPixel(px + ex, py + ey);
            Assert.True(edge.Green > 200 && edge.Blue < 60, $"key {key} at {angle}°: the top is not on top ({edge})");
        }
    }
}
