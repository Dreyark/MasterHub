using MasterHub.Core.LiveValues;
using MasterHub.Core.Native;
using MasterHub.Core.Razer;
using MasterHub.Core.Wooting;

namespace MasterHub.Core.Tests;

/// <summary>The drivers of the Razer mouse and the Wooting keyboard, on made-up devices that answer like the real ones.</summary>
public class PeripheralTests
{
    // ── Razer ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheMouse_IsLeftAlone_UntilAKeyNeedsIt()
    {
        var pc = new FakeHid(new FakeMouse());
        using var razer = new RazerService(pc);

        Assert.Equal(0, pc.Searches);
        Assert.Equal("", razer.ConnectedDeviceName);

        Assert.True(razer.SetDpi(1600));
        Assert.Equal("Razer Viper Mini Signature Edition (Wireless)", razer.ConnectedDeviceName);
    }

    [Fact]
    public void Dpi_GoesToTheMouse_ForBothDirections()
    {
        var mouse = new FakeMouse();
        using var razer = new RazerService(new FakeHid(mouse));

        Assert.True(razer.SetDpi(1600));
        Assert.Equal(1600, mouse.Dpi);
        Assert.Equal([0x00, 0x06, 0x40, 0x06, 0x40, 0x00, 0x00], mouse.Last(0x04, 0x05)[9..16]);
        Assert.Equal(7, mouse.Last(0x04, 0x05)[6]);
    }

    [Theory]
    [InlineData(800, 1, 1600)]
    [InlineData(800, -1, 400)]
    [InlineData(5000, 1, 6400)]    // between two stages: the next one in the direction, never the other way
    [InlineData(5000, -1, 3200)]
    [InlineData(6400, 1, 6400)]
    [InlineData(400, -1, 400)]
    [InlineData(12000, 1, 6400)]
    public void CyclingDpi_CountsFromWhatTheMouseHas(int now, int direction, int expected)
    {
        var mouse = new FakeMouse();
        using var razer = new RazerService(new FakeHid(mouse));
        razer.SetDpi(800);
        mouse.Dpi = now;   // the button on the mouse

        Assert.True(razer.CycleDpi(direction));
        Assert.Equal(expected, mouse.Dpi);
    }

    [Fact]
    public void CyclingDpi_StartsOverAfterTheLastStage()
    {
        var mouse = new FakeMouse { Dpi = 3200 };
        using var razer = new RazerService(new FakeHid(mouse));

        razer.CycleDpiNext();
        Assert.Equal(6400, mouse.Dpi);
        razer.CycleDpiNext();
        Assert.Equal(400, mouse.Dpi);
    }

    [Fact]
    public void AHighPollingRate_IsNotSentWithTheOldCommand_ThatWouldLowerItTo1000()
    {
        var mouse = new FakeMouse();
        using var razer = new RazerService(new FakeHid(mouse));

        Assert.True(razer.SetPollingRate(8000));
        Assert.Equal(8000, mouse.PollingRate);
        Assert.False(mouse.Got(0x00, 0x05));
    }

    [Fact]
    public void AnOldMouse_TakesTheOldCommand_AndRefusesMoreThan1000()
    {
        var mouse = new FakeMouse { KnowsHighRates = false };
        using var razer = new RazerService(new FakeHid(mouse));

        Assert.True(razer.SetPollingRate(500));
        Assert.Equal(500, mouse.PollingRate);
        Assert.False(razer.SetPollingRate(4000));
        Assert.Equal(500, mouse.PollingRate);
    }

    [Fact]
    public void ARateThatDoesNotExist_IsRefused_NotTurnedInto1000()
    {
        var mouse = new FakeMouse();
        using var razer = new RazerService(new FakeHid(mouse));

        Assert.False(razer.SetPollingRate(333));
        Assert.Empty(mouse.Received);
    }

    [Fact]
    public void CyclingThePollingRate_StartsAtTheRateOfTheMouse()
    {
        var mouse = new FakeMouse { PollingRate = 2000 };
        using var razer = new RazerService(new FakeHid(mouse));

        Assert.True(razer.CyclePollingRate(1));
        Assert.Equal(4000, mouse.PollingRate);
        razer.CyclePollingRateNext();
        razer.CyclePollingRateNext();
        Assert.Equal(125, mouse.PollingRate);
    }

    [Fact]
    public void AMouseThatSaysNothing_CountsAsReached_AndOneThatRefusesDoesNot()
    {
        var mouse = new FakeMouse { IsSilent = true };
        using var razer = new RazerService(new FakeHid(mouse));
        Assert.True(razer.SetDpi(1600));

        mouse.IsSilent = false;
        mouse.Refuses = true;
        Assert.False(razer.SetDpi(3200));
    }

    [Fact]
    public void WithoutAMouse_EveryCommandFails()
    {
        using var razer = new RazerService(new FakeHid());

        Assert.False(razer.SetDpi(800));
        Assert.False(razer.CycleDpi(1));
        Assert.False(razer.CycleDpiNext());
        Assert.False(razer.SetPollingRate(1000));
        Assert.False(razer.CyclePollingRate(1));
        Assert.Null(razer.ReadBattery());
    }

    [Fact]
    public void AMousePluggedInElsewhere_IsFoundAgain()
    {
        var pc = new FakeHid(new FakeMouse());
        using var razer = new RazerService(pc);
        razer.SetDpi(800);

        // from wireless to cable: another device with another path
        pc.Devices[0].IsGone = true;
        var cable = new FakeMouse(@"\\?\hid#vid_1532&pid_009e&mi_00#8&2", 0x009E) { Dpi = 3200 };
        pc.Devices.Add(cable);

        Assert.True(razer.CycleDpi(1));
        Assert.Equal(6400, cable.Dpi);
        Assert.Equal("Razer Viper Mini Signature Edition (Wired)", razer.ConnectedDeviceName);
    }

    [Fact]
    public void TheInterfaceOfTheMouseItself_IsPreferred()
    {
        var other = new FakeMouse(@"\\?\hid#vid_1532&pid_009f&mi_01&col05#8&1");
        var tooShort = new FakeMouse(@"\\?\hid#vid_1532&pid_009f&mi_00#8&0") { FeatureLength = 8 };
        var main = new FakeMouse();
        using var razer = new RazerService(new FakeHid(other, tooShort, main));

        razer.SetDpi(1600);

        Assert.Equal(1600, main.Dpi);
        Assert.Empty(other.Received);
        Assert.Empty(tooShort.Received);
    }

    [Theory]
    [InlineData(255, 0, 100, false)]
    [InlineData(90, 1, 35, true)]      // the level is 0 … 255, not a percentage
    public void TheBattery_IsReadInPercent(int level, int charging, int percent, bool isCharging)
    {
        using var razer = new RazerService(new FakeHid(new FakeMouse { BatteryLevel = level, Charging = charging }));

        Assert.Equal(new RazerBattery(percent, isCharging), razer.ReadBattery());
    }

    [Fact]
    public void ASleepingMouse_KeepsItsLastCharge_AndOneWithoutABatteryHasNone()
    {
        var mouse = new FakeMouse { BatteryLevel = 128 };
        using var razer = new RazerService(new FakeHid(mouse));
        var before = razer.ReadBattery();
        mouse.IsSilent = true;

        Assert.Equal(50, before?.Percent);
        Assert.Equal(before, razer.ReadBattery());

        using var wired = new RazerService(new FakeHid(new FakeMouse { BatteryLevel = 0 }));
        Assert.Null(wired.ReadBattery());
    }

    [Fact]
    public async Task TheBattery_AsALiveValue_AsksAtMostOnceAMinute()
    {
        RazerBattery? battery = new(15, true);
        int asked = 0;
        var clock = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        using var service = new LiveValueService(now: () => clock, mouseBattery: () => { asked++; return battery; });
        var key = new LiveValueSettings { Kind = LiveValueSourceKind.MouseBattery, RefreshSeconds = 5, WarnAt = 20, AlertAt = 10, Maximum = 100, Worse = WorseWhen.Lower };
        service.SetDemand([key]);

        await service.TickAsync();
        var shown = LiveValueFormatter.Render(service.GetReading(key), key);
        Assert.Equal(("15% ⚡", LiveSeverity.Warning, 0.15), (shown.Text, shown.Severity, shown.Percent));

        clock += TimeSpan.FromSeconds(30);
        await service.TickAsync();
        Assert.Equal(1, asked);

        clock += TimeSpan.FromSeconds(31);
        battery = null;   // the mouse is gone
        await service.TickAsync();
        Assert.Equal(LiveReadingState.Error, service.GetReading(key).State);
    }

    // ── Wooting ─────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0x1337, 0x00, 0xD0)]
    [InlineData(0xFF55, 0x01, 0xD1)]
    public void SwitchingAProfile_LoadsAndActivatesIt_InTheFormOfTheKeyboard(int usagePage, int reportId, int magic)
    {
        var keyboard = new FakeKeyboard { UsagePage = (ushort)usagePage };
        var wooting = new WootingService(new FakeHid(keyboard));

        Assert.True(wooting.SwitchProfile(2));

        Assert.Equal(2, keyboard.Profile);
        Assert.All(keyboard.Received, r => Assert.Equal([(byte)reportId, (byte)magic, 0xDA], r[..3]));
        Assert.Equal([WootingService.ReloadProfile, WootingService.ActivateProfile, WootingService.ResetAll, WootingService.RefreshColors, WootingService.GetProfileIndex],
            keyboard.Received.Select(r => r[3]).Where(c => c != WootingService.GetProfileMetadata));
    }

    [Fact]
    public void AnEmptySlot_IsAFailure_AndCyclingLeavesItOut()
    {
        var keyboard = new FakeKeyboard { Filled = [0, 1, 3] };
        var wooting = new WootingService(new FakeHid(keyboard));

        Assert.False(wooting.SwitchProfile(2));
        Assert.Equal(0, keyboard.Profile);

        Assert.True(wooting.CycleProfile(1));
        Assert.Equal(1, keyboard.Profile);
        Assert.True(wooting.CycleProfile(1));
        Assert.Equal(3, keyboard.Profile);
        Assert.True(wooting.CycleProfile(1));
        Assert.Equal(0, keyboard.Profile);
        Assert.True(wooting.CycleProfile(-1));
        Assert.Equal(3, keyboard.Profile);
    }

    [Fact]
    public void CyclingCounts_FromTheProfileChosenOnTheKeyboard()
    {
        var keyboard = new FakeKeyboard();
        var wooting = new WootingService(new FakeHid(keyboard));
        wooting.SwitchProfile(0);
        keyboard.Profile = 2;

        wooting.CycleProfile(1);
        Assert.Equal(3, keyboard.Profile);
    }

    [Fact]
    public void AKeyboardWithoutTheRightToRead_StillSwitches()
    {
        var keyboard = new FakeKeyboard { CanBeRead = false };
        var wooting = new WootingService(new FakeHid(keyboard));

        Assert.True(wooting.SwitchProfile(1));
        Assert.Equal(1, keyboard.Profile);
        Assert.True(wooting.CycleProfile(1));
        Assert.Equal(2, keyboard.Profile);
    }

    [Fact]
    public void AKeyboardPluggedInElsewhere_IsFoundAgain_AndNoneIsAFailure()
    {
        var pc = new FakeHid(new FakeKeyboard());
        var wooting = new WootingService(pc);
        Assert.True(wooting.SwitchProfile(1));

        pc.Devices[0].IsGone = true;
        Assert.False(wooting.SwitchProfile(2));

        var again = new FakeKeyboard(@"\\?\hid#vid_31e3&pid_1310&mi_02#9&9");
        pc.Devices.Add(again);
        Assert.True(wooting.SwitchProfile(2));
        Assert.Equal(2, again.Profile);
        Assert.Equal("Wooting 60HE (ARM)", wooting.ConnectedDeviceName);
    }

    // ── made-up devices ─────────────────────────────────────────────────────────────────────

    private sealed class FakeHid(params FakeDevice[] devices) : IHidDevices
    {
        public List<FakeDevice> Devices { get; } = [.. devices];
        public int Searches { get; private set; }

        public IReadOnlyList<HidInterface> Find(params ushort[] vendorIds)
        {
            Searches++;
            return [.. Devices.Where(d => !d.IsGone && vendorIds.Any(v => d.Path.Contains($"vid_{v:x4}"))).Select(d => d.Describe())];
        }

        public IHidLink? Open(string path, bool forReading) =>
            Devices.FirstOrDefault(d => d.Path == path && !d.IsGone && (d.CanBeRead || !forReading)) is { } device ? new Link(device) : null;

        private sealed class Link(FakeDevice device) : IHidLink
        {
            public bool SetFeature(byte[] report)
            {
                if (device.IsGone) return false;
                device.Received.Add(report);
                device.Take(report);
                return true;
            }

            public bool GetFeature(byte[] report) => !device.IsGone && Copy(report) > 0;
            public int Read(byte[] buffer, int timeoutMs) => device.IsGone ? 0 : Copy(buffer);
            public void Dispose() { }

            private int Copy(byte[] target)
            {
                if (device.IsSilent || device.Answer == null) return 0;
                int length = Math.Min(target.Length, device.Answer.Length);
                Array.Copy(device.Answer, target, length);
                return length;
            }
        }
    }

    private abstract class FakeDevice(string path)
    {
        public string Path => path;
        public bool IsGone { get; set; }
        public bool IsSilent { get; set; }
        public bool CanBeRead { get; set; } = true;
        public byte[]? Answer { get; protected set; }
        public List<byte[]> Received { get; } = [];
        public abstract HidInterface Describe();
        public abstract void Take(byte[] report);
    }

    private sealed class FakeMouse(string path = @"\\?\hid#vid_1532&pid_009f&mi_00#8&1", ushort product = 0x009F) : FakeDevice(path)
    {
        public int Dpi { get; set; } = 800;
        public int PollingRate { get; set; } = 1000;
        public int BatteryLevel { get; set; } = 200;
        public int Charging { get; set; }
        public bool KnowsHighRates { get; set; } = true;
        public bool Refuses { get; set; }
        public int FeatureLength { get; set; } = 91;

        public override HidInterface Describe() => new(Path, product, "", 1, 0, FeatureLength);
        public bool Got(byte commandClass, byte id) => Received.Any(r => r[7] == commandClass && r[8] == id);
        public byte[] Last(byte commandClass, byte id) => Received.Last(r => r[7] == commandClass && r[8] == id);

        public override void Take(byte[] report)
        {
            Assert.Equal(91, report.Length);
            byte checksum = 0;
            for (int i = 3; i <= 88; i++) checksum ^= report[i];
            Assert.Equal(checksum, report[89]);

            var answer = (byte[])report.Clone();
            answer[1] = RazerProtocol.StatusOk;
            bool isModern = report[7] == 0x00 && report[8] is 0x40 or 0xC0;
            if (Refuses || (isModern && !KnowsHighRates)) answer[1] = RazerProtocol.StatusNotSupported;
            else switch ((report[7], report[8]))
            {
                case (0x04, 0x05): Dpi = (report[10] << 8) | report[11]; break;
                case (0x04, 0x85): (answer[10], answer[11]) = ((byte)(Dpi >> 8), (byte)Dpi); break;
                case (0x00, 0x40): PollingRate = RazerProtocol.FromModernRate(report[10]); break;
                case (0x00, 0xC0): answer[10] = RazerProtocol.ModernRate(PollingRate); break;
                case (0x00, 0x05): PollingRate = RazerProtocol.FromLegacyRate(report[9]); break;
                case (0x00, 0x85): answer[9] = RazerProtocol.LegacyRate(PollingRate); break;
                case (0x07, 0x80): answer[10] = (byte)BatteryLevel; break;
                case (0x07, 0x84): answer[10] = (byte)Charging; break;
                default: Assert.Fail($"unknown command {report[7]:X2} {report[8]:X2}"); break;
            }
            Answer = answer;
        }
    }

    private sealed class FakeKeyboard(string path = @"\\?\hid#vid_31e3&pid_1310&mi_02#9&1") : FakeDevice(path)
    {
        public ushort UsagePage { get; set; } = 0xFF55;
        public int Profile { get; set; }
        public int[] Filled { get; set; } = [0, 1, 2, 3];

        public override HidInterface Describe() => new(Path, 0x1310, "", UsagePage, 65, 8);

        public override void Take(byte[] report)
        {
            Assert.Equal(8, report.Length);
            byte[] data = [];
            switch (report[3])
            {
                case WootingService.GetProfileIndex: data = [(byte)Profile]; break;
                case WootingService.GetProfileMetadata when Filled.Contains(report[4]): data = [0x0A, 1, (byte)'A']; break;
                case WootingService.ActivateProfile when Filled.Contains(report[4]): Profile = report[4]; break;
            }
            Answer = [report[0], report[1], 0xDA, report[3], WootingService.StatusOk, (byte)data.Length, .. data, .. new byte[20]];
        }
    }
}
