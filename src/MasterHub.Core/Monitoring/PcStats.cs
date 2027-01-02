using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.LiveValues;

namespace MasterHub.Core.Monitoring;

/// <summary>What a live value can show about this computer.</summary>
public enum PcStat
{
    CpuLoad = 0,
    CpuTemperature = 1,
    GpuLoad = 2,
    GpuTemperature = 3,
    /// <summary>Memory in use, in percent.</summary>
    MemoryLoad = 4,
    /// <summary>Memory in use, in GB.</summary>
    MemoryUsed = 5,
    /// <summary>In Mb/s, as internet speeds are given.</summary>
    Download = 6,
    Upload = 7,
    /// <summary>In MB/s, all disks together.</summary>
    DiskRead = 8,
    DiskWrite = 9,
    /// <summary>How full a drive is, in percent.</summary>
    DriveUsed = 10,
    /// <summary>Free space on a drive, in GB.</summary>
    DriveFree = 11,
    /// <summary>Frames per second of the game in front; nothing on the desktop or when no program counts them.</summary>
    Fps = 12
}

/// <summary>Reads this computer for a live value. The monitor samples only what <see cref="MetricsOf"/> asks for.</summary>
public sealed class PcStatReader(ISystemMonitorService monitor)
{
    private static readonly TimeSpan DriveTimeout = TimeSpan.FromSeconds(2);

    /// <summary>What the monitor has to sample; nothing for the drives, which are asked directly.</summary>
    public static MonitorMetrics MetricsOf(PcStat stat) => stat switch
    {
        PcStat.CpuLoad => MonitorMetrics.Cpu,
        PcStat.CpuTemperature => MonitorMetrics.CpuTemperature | MonitorMetrics.Gpu,
        PcStat.GpuLoad or PcStat.GpuTemperature => MonitorMetrics.Gpu,
        PcStat.MemoryLoad or PcStat.MemoryUsed => MonitorMetrics.Ram,
        PcStat.Download or PcStat.Upload => MonitorMetrics.Network,
        PcStat.DiskRead or PcStat.DiskWrite => MonitorMetrics.Disk,
        PcStat.Fps => MonitorMetrics.Fps | MonitorMetrics.Gpu,
        _ => MonitorMetrics.None
    };

    public static bool TakesDrive(PcStat stat) => stat is PcStat.DriveUsed or PcStat.DriveFree;

    /// <summary>"d", "D:" and "D:\\" are the same drive; empty = the one Windows is on. <c>null</c> for anything else (a path, a share).</summary>
    public static string? DriveRoot(string? drive)
    {
        string text = (drive ?? "").Trim().TrimEnd('\\', '/').TrimEnd(':');
        if (text.Length == 0) return string.IsNullOrWhiteSpace(drive) ? Path.GetPathRoot(Environment.SystemDirectory) : null;
        return text.Length == 1 && char.IsAsciiLetter(text[0]) ? char.ToUpperInvariant(text[0]) + ":\\" : null;
    }

    /// <summary><c>null</c> when this computer does not tell (no sensor, no such drive, or nothing sampled yet).</summary>
    public async Task<LiveReading?> ReadAsync(PcStat stat, string drive, CancellationToken ct = default)
    {
        if (TakesDrive(stat))
        {
            // a mapped drive whose server is off answers only after about 20 s
            if (DriveRoot(drive) is not { } root || await Task.Run(() => Space(root), ct).WaitAsync(DriveTimeout, ct).ConfigureAwait(false) is not { } space) return null;
            return stat == PcStat.DriveUsed ? Value((space.Total - space.Free) * 100d / space.Total, "0", "%")
                : Value(space.Free / 1073741824d, space.Free < 10L * 1073741824 ? "0.#" : "0", " GB");
        }

        return stat switch
        {
            PcStat.CpuLoad => Value(monitor.CpuUsagePercent, "0", "%"),
            PcStat.CpuTemperature => monitor.CpuTemperatureIsMeasured ? Temperature(monitor.CpuTemperatureCelsius) : null,   // not the estimate
            PcStat.GpuLoad => Value(monitor.GpuUsagePercent, "0", "%"),
            PcStat.GpuTemperature => Temperature(monitor.GpuTemperatureCelsius),
            PcStat.MemoryLoad => monitor.RamTotalMb > 0 ? Value(monitor.RamUsagePercent, "0", "%") : null,
            PcStat.MemoryUsed => monitor.RamTotalMb > 0 ? Value(monitor.RamUsageMb / 1024, "0.0", " GB") : null,
            PcStat.Download => Value(monitor.NetworkDownloadMbps, "0.#", " Mb/s"),
            PcStat.Upload => Value(monitor.NetworkUploadMbps, "0.#", " Mb/s"),
            PcStat.DiskRead => Value(monitor.DiskReadMbps, "0.#", " MB/s"),
            PcStat.DiskWrite => Value(monitor.DiskWriteMbps, "0.#", " MB/s"),
            // no number on the desktop, or when only the refresh rate of the screen is known: "too few frames" must not colour the key there
            _ => monitor.FpsIsMeasured && monitor.CurrentFps > 0 ? Value(monitor.CurrentFps, "0", " FPS") : new LiveReading(LiveReadingState.Ok, "–")
        };
    }

    private static (long Total, long Free)? Space(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            return drive.IsReady && drive.TotalSize > 0 ? (drive.TotalSize, drive.TotalFreeSpace) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Ignored(ex);
            return null;
        }
    }

    private static LiveReading? Temperature(float celsius) => celsius > 0 ? Value(celsius, "0", "°") : null;

    private static LiveReading Value(double value, string format, string unit) =>
        new(LiveReadingState.Ok, value.ToString(format, CultureInfo.InvariantCulture) + unit, value);
}
