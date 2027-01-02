using System.IO;
using System.Reflection;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Monitoring;

namespace MasterHub.Core.Tests;

/// <summary>What a live value reads from this computer. The monitor is made up; only the drive with Windows is really asked.</summary>
public class PcStatTests
{
    public class FakeMonitor : DispatchProxy
    {
        public Dictionary<string, object> Values { get; } = new();

        public static (ISystemMonitorService Service, Dictionary<string, object> Values) Start()
        {
            var service = Create<ISystemMonitorService, FakeMonitor>();
            return (service, ((FakeMonitor)(object)service).Values);
        }

        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            Values.TryGetValue(m!.Name[4..], out var value) ? value : Activator.CreateInstance(m.ReturnType);
    }

    [Theory]
    [InlineData(PcStat.CpuLoad, "CpuUsagePercent", 42.4f, "42%", 42.4)]
    [InlineData(PcStat.GpuLoad, "GpuUsagePercent", 0f, "0%", 0)]
    [InlineData(PcStat.GpuTemperature, "GpuTemperatureCelsius", 61f, "61°", 61)]
    [InlineData(PcStat.MemoryLoad, "RamUsagePercent", 50f, "50%", 50)]
    [InlineData(PcStat.MemoryUsed, "RamUsageMb", 16384f, "16.0 GB", 16)]
    [InlineData(PcStat.Download, "NetworkDownloadMbps", 93.5f, "93.5 Mb/s", 93.5)]
    [InlineData(PcStat.Upload, "NetworkUploadMbps", 0f, "0 Mb/s", 0)]
    [InlineData(PcStat.DiskRead, "DiskReadMbps", 512f, "512 MB/s", 512)]
    [InlineData(PcStat.DiskWrite, "DiskWriteMbps", 1.5f, "1.5 MB/s", 1.5)]
    public async Task EachValue_ComesWithItsUnit(PcStat stat, string property, float value, string text, double number)
    {
        var (monitor, values) = FakeMonitor.Start();
        values["RamTotalMb"] = 32768f;
        values[property] = value;

        var reading = await new PcStatReader(monitor).ReadAsync(stat, "");

        Assert.Equal((LiveReadingState.Ok, text), (reading!.State, reading.Raw));
        Assert.Equal(number, reading.Numeric!.Value, 2);
    }

    [Fact]
    public async Task WhatIsOnlyEstimated_IsNotShownAsMeasured()
    {
        var (monitor, values) = FakeMonitor.Start();
        var reader = new PcStatReader(monitor);
        values["CpuTemperatureCelsius"] = 95f;
        values["CurrentFps"] = 144f;

        Assert.Null(await reader.ReadAsync(PcStat.CpuTemperature, ""));
        var fps = await reader.ReadAsync(PcStat.Fps, "");
        Assert.Equal(("–", null), (fps!.Raw, fps.Numeric));   // no number: no limit is reached

        values["CpuTemperatureIsMeasured"] = values["FpsIsMeasured"] = true;
        Assert.Equal("95°", (await reader.ReadAsync(PcStat.CpuTemperature, ""))!.Raw);
        Assert.Equal("144 FPS", (await reader.ReadAsync(PcStat.Fps, ""))!.Raw);
        values["CurrentFps"] = 0f;
        Assert.Null((await reader.ReadAsync(PcStat.Fps, ""))!.Numeric);

        Assert.Null(await reader.ReadAsync(PcStat.GpuTemperature, ""));   // no sensor
        Assert.Null(await reader.ReadAsync(PcStat.MemoryLoad, ""));       // nothing sampled yet
    }

    [Theory]
    [InlineData("d", "D:\\")]
    [InlineData(" D: ", "D:\\")]
    [InlineData("d:/", "D:\\")]
    [InlineData(@"D:\", "D:\\")]
    [InlineData(":", null)]
    [InlineData(@"D:\Games", null)]
    [InlineData(@"\\server\share", null)]
    public void ADrive_IsOneLetter(string text, string? root) => Assert.Equal(root, PcStatReader.DriveRoot(text));

    [Fact]
    public async Task ADrive_IsAskedDirectly()
    {
        var reader = new PcStatReader(FakeMonitor.Start().Service);
        Assert.Equal(Path.GetPathRoot(Environment.SystemDirectory), PcStatReader.DriveRoot(""));
        Assert.InRange((await reader.ReadAsync(PcStat.DriveUsed, ""))!.Numeric!.Value, 0.1, 100);
        Assert.EndsWith(" GB", (await reader.ReadAsync(PcStat.DriveFree, ""))!.Raw);
        Assert.Null(await reader.ReadAsync(PcStat.DriveFree, "nonsense"));

        char? unused = "QXYZBA".Cast<char?>().FirstOrDefault(c => !Directory.GetLogicalDrives().Contains(c + ":\\"));
        if (unused != null) Assert.Null(await reader.ReadAsync(PcStat.DriveUsed, unused.ToString()!));
    }

    [Fact]
    public async Task TheComputer_IsAskedEverySecondIfWanted_ItsDrivesLessOften()
    {
        var (monitor, values) = FakeMonitor.Start();
        var clock = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        using var live = new LiveValueService(now: () => clock, computer: new PcStatReader(monitor).ReadAsync);
        var load = new LiveValueSettings { Kind = LiveValueSourceKind.Computer, RefreshSeconds = 1, AlertAt = 90 };
        var drive = new LiveValueSettings { Kind = LiveValueSourceKind.Computer, PcStat = PcStat.DriveUsed, RefreshSeconds = 1 };
        Assert.True(load.IsConfigured);
        Assert.Equal((1, 10), (load.EffectiveRefreshSeconds, drive.EffectiveRefreshSeconds));
        Assert.NotEqual(drive.SourceId(), new LiveValueSettings { Kind = LiveValueSourceKind.Computer, PcStat = PcStat.DriveUsed, Drive = "D:" }.SourceId());

        live.SetDemand([load]);
        await live.TickAsync();
        values["CpuUsagePercent"] = 97f;
        clock += TimeSpan.FromMilliseconds(950);   // the timer came a little early
        await live.TickAsync();

        var shown = LiveValueFormatter.Render(live.GetReading(load), load);
        Assert.Equal(("97%", LiveSeverity.Alert), (shown.Text, shown.Severity));
    }

    [Fact]
    public void OnlyWhatIsShown_IsSampled()
    {
        Assert.Equal(MonitorMetrics.Cpu, PcStatReader.MetricsOf(PcStat.CpuLoad));
        Assert.Equal(MonitorMetrics.None, PcStatReader.MetricsOf(PcStat.DriveFree));
        foreach (var stat in Enum.GetValues<PcStat>().Where(s => !PcStatReader.TakesDrive(s))) Assert.NotEqual(MonitorMetrics.None, PcStatReader.MetricsOf(stat));
    }
}
