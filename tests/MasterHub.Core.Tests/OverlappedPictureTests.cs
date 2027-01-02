using System.Diagnostics;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Native;

namespace MasterHub.Core.Tests;

/// <summary>P-07: the parts of a picture on their way several at a time. The modules are pipes, so these are the real writes of Windows.</summary>
public class OverlappedPictureTests
{
    private const ushort Keys = 0x01FE;

    private static byte[] Picture(int length) => Enumerable.Range(0, length).Select(i => (byte)(i * 31 >> 3)).ToArray();

    private static byte[] Joined(IEnumerable<byte[]> reports) => reports.SelectMany(r => r.Skip(8).Take(r[4] | r[5] << 8)).ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(312)]
    [InlineData(313)]
    [InlineData(312 * 8)]
    [InlineData(312 * 8 + 1)]
    [InlineData(120_000)]
    public void BothWays_SendTheSameReports_InTheSameOrder(int length)
    {
        var reports = new List<byte[]>();
        using var pipe = new ModulePipe(Keys, "K1", r => { lock (reports) reports.Add(r); });
        byte[] picture = Picture(length);
        byte[][] Sent(bool overlap)
        {
            lock (reports) reports.Clear();
            pipe.Handle.OverlapPictures = overlap;
            Assert.Equal(0, pipe.Handle.DisplayPictureOnButton(7, picture, picture.Length));
            int parts = (length + 311) / 312;
            Assert.True(SpinWait.SpinUntil(() => { lock (reports) return reports.Count == parts; }, 10_000));
            lock (reports) return reports.ToArray();
        }

        var plain = Sent(false);
        var fast = Sent(true);

        Assert.Equal(plain, fast);
        Assert.Equal(picture, Joined(fast));
        Assert.Equal(1, fast[^1][7]);
    }

    [Fact]
    public async Task PicturesFromSeveralThreads_DoNotMix_AlsoWithOtherReportsBetweenThem()
    {
        var reports = new List<byte[]>();
        using var pipe = new ModulePipe(Keys, "K1", r => { lock (reports) reports.Add(r); });
        pipe.Handle.OverlapPictures = true;
        byte[] picture = Picture(9_000);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(key => Task.Run(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                Assert.Equal(0, pipe.Handle.DisplayPictureOnButton((byte)key, picture, picture.Length));
                Assert.Equal(0, pipe.Handle.AdjustLedSpeed(3));
            }
        })));
        Assert.True(SpinWait.SpinUntil(() => { lock (reports) return reports.Count == 100 * 29 + 100; }, 10_000));

        int next = 0, key = -1;
        foreach (var report in reports)
        {
            if (report[1] != ReportBuilders.OpcodeKeyPicture) { Assert.Equal(0, next); continue; }   // never inside a picture
            if (next == 0) key = report[6];
            Assert.Equal((next, key), (report[2] | report[3] << 8, report[6]));
            next = report[7] == 1 ? 0 : next + 1;
        }
        Assert.Equal(0, next);
    }

    [Fact]
    public async Task AHandBack_StopsAPictureThatIsStuck_AndNothingIsSentAfterwards()
    {
        using var go = new ManualResetEventSlim();
        int arrived = 0;
        using var pipe = new ModulePipe(Keys, "K1", _ => { go.Wait(); Interlocked.Increment(ref arrived); });
        pipe.Handle.FeatureSink = _ => 0;
        pipe.Handle.OverlapPictures = true;
        byte[] picture = Picture(400_000);

        var sending = Task.Run(() => pipe.Handle.DisplayPanoramicPicture(picture, picture.Length));
        await Task.Delay(100);
        Assert.False(sending.IsCompleted);   // more than the pipe takes while nobody reads
        Assert.Equal(0, pipe.Handle.Release(waitForPictureMs: 50));
        go.Set();

        Assert.Equal(MasterHubDeviceHandle.ResultReleased, await sending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(MasterHubDeviceHandle.ResultReleased, pipe.Handle.DisplayPictureOnButton(0, picture, 500));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref arrived) > 0, 10_000));
        await Task.Delay(200);
        Assert.InRange(Volatile.Read(ref arrived), 1, picture.Length / 312);   // it ended early
    }

    [Fact]
    public async Task AModuleThatTakesNothing_TimesOut_AndTheHandleGoesOnWorking()
    {
        using var go = new ManualResetEventSlim();
        using var pipe = new ModulePipe(Keys, "K1", _ => go.Wait());
        pipe.Handle.OverlapPictures = true;
        byte[] picture = Picture(400_000);

        var watch = Stopwatch.StartNew();
        Assert.Equal(2, await Task.Run(() => pipe.Handle.DisplayPanoramicPicture(picture, picture.Length)).WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.InRange(watch.ElapsedMilliseconds, 1_500, 12_000);
        Assert.True(pipe.Handle.IsValid);

        go.Set();
        Assert.Equal(0, pipe.Handle.DisplayPictureOnButton(0, picture, 5_000));
    }

    [Fact]
    public async Task ClosingTheModuleInTheMiddleOfAPicture_EndsIt()
    {
        for (int i = 0; i < 20; i++)
        {
            using var go = new ManualResetEventSlim();
            var pipe = new ModulePipe(Keys, "K1", _ => go.Wait());
            pipe.Handle.OverlapPictures = true;
            byte[] picture = Picture(400_000);
            var sending = Task.Run(() => pipe.Handle.DisplayPanoramicPicture(picture, picture.Length));
            await Task.Delay(i);

            pipe.Dispose();
            go.Set();

            Assert.NotEqual(0, await sending.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.False(pipe.Handle.IsValid);
        }
    }

    [Fact]
    public async Task TheMeasurement_SendsEveryPictureBothWays_AndLeavesTheSwitchAlone()
    {
        using var deck = new VirtualDeck();
        deck.DiscoverAndConnect();
        var keys = () => deck.Modules.Single(m => m.Type == MasterHubModuleType.KeyDeck15);
        int before = keys().Pictures, rounds = 0;

        var speed = await PictureSpeedTest.RunAsync(deck, _ => rounds++, delay: (_, _) => Task.CompletedTask);

        Assert.NotNull(speed);
        Assert.Equal(PictureSpeedTest.Rounds, rounds);
        Assert.True(SpinWait.SpinUntil(() => keys().Pictures == before + 240, 10_000), $"{keys().Pictures - before}");
        Assert.Equal(0, keys().BrokenPictures);
        Assert.All(new[] { speed.KeyPlain, speed.KeyFast, speed.PanelPlain, speed.PanelFast }, t => Assert.True(t.Median > 0 && t.Slowest >= t.Median));
        Assert.False(deck.OverlapPictures);
        Assert.False(deck.IsModuleHeld(MasterHubModuleType.KeyDeck15));

        deck.Attach(MasterHubModuleType.KeyDeck15, false);
        Assert.Null(await PictureSpeedTest.RunAsync(deck));
    }

    [Fact]
    public void TheSwitch_ReachesModulesThatAreThere_AndThoseThatComeLater()
    {
        using var deck = new SwitchDeck();
        deck.DiscoverAndConnect();
        Assert.False(deck.Opened.Single().OverlapPictures);

        deck.OverlapPictures = true;
        Assert.True(deck.Opened.Single().OverlapPictures);
        deck.DiscoverAndConnect();
        Assert.Equal(2, deck.Opened.Count);
        Assert.True(deck.Opened[1].OverlapPictures);
    }

    private sealed class SwitchDeck : MasterHubManager
    {
        private readonly List<ModulePipe> _pipes = new();
        public List<MasterHubDeviceHandle> Opened { get; } = new();

        internal override List<DeviceInfo> ScanUsbDevices() =>
            [new() { ModuleType = MasterHubModuleType.KeyDeck15, VendorId = 0x2516, ProductId = Keys, SerialNumber = "K1", Name = "Keys" }];

        internal override MasterHubDeviceHandle? OpenModule(DeviceInfo dev)
        {
            var pipe = new ModulePipe(dev.ProductId, dev.SerialNumber, _ => { });
            pipe.Handle.FeatureSink = _ => 0;
            _pipes.Add(pipe);
            Opened.Add(pipe.Handle);
            return pipe.Handle;
        }

        internal override void Wait(int milliseconds) { }
    }

    [Fact]
    public void Times_AreTheMedianAndTheSlowest()
    {
        Assert.Equal(new PictureTimes(2, 9), PictureTimes.Of([9, 1, 2]));
        Assert.Equal(new PictureTimes(2.5, 9), PictureTimes.Of([9, 1, 2, 3]));
        Assert.Equal(default, PictureTimes.Of([]));
    }

    [Fact]
    public void TheScreenModules_AreFoundAmongTheUsbDevices()
    {
        var found = MasterHubManager.FindScreens(
        [
            @"USB\VID_2516&PID_131E\ABC123", @"usb\vid_2516&pid_1312\6&1a2b&0&3", @"USB\VID_2516&PID_01FE\KEYS1",
            @"USB\VID_2516&PID_131E&MI_00\7&1&0&0000", @"USB\VID_046D&PID_131E\X", @"USB\ROOT_HUB30\4&1"
        ]).ToList();

        Assert.Equal(new[] { ((ushort)0x131E, "ABC123"), ((ushort)0x1312, "6&1a2b&0&3") }, found.Select(d => (d.ProductId, d.SerialNumber)));
        Assert.All(found, d => Assert.Equal(MasterHubModuleType.ScreenDisplay, d.ModuleType));
    }

    [Fact]
    public void WindowsNamesTheUsbDevices()
    {
        Assert.All(UsbInstances.Present(), id => Assert.StartsWith(@"USB\", id, StringComparison.OrdinalIgnoreCase));   // a build machine may have none
    }
}
