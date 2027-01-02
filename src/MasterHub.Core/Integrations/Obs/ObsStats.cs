using System;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Obs;

/// <summary>What a live value can show about OBS.</summary>
public enum ObsStat
{
    /// <summary>Frames of the running stream that did not get through, in percent.</summary>
    DroppedFrames = 0,
    /// <summary>What the stream sends, in kb/s.</summary>
    Bitrate = 1,
    /// <summary>How long the stream has been running (limits count in minutes).</summary>
    StreamTime = 2,
    /// <summary>How long the recording has been running (limits count in minutes).</summary>
    RecordTime = 3,
    Fps = 4,
    /// <summary>Processor load of OBS itself, in percent.</summary>
    Cpu = 5,
    /// <summary>Room left on the disk for recordings, in GB.</summary>
    FreeSpace = 6
}

/// <summary>Reads the statistics of OBS for a live value (<c>GetStreamStatus</c>, <c>GetRecordStatus</c>, <c>GetStats</c>).</summary>
public sealed class ObsStatReader(IObsService obs)
{
    private readonly object _lock = new();
    private (double Bytes, double Ms, double Rate)? _sent;   // the bitrate is what was sent between two readings

    /// <summary><c>null</c> when OBS is not connected or gave no answer.</summary>
    public async Task<LiveReading?> ReadAsync(ObsStat stat, CancellationToken ct = default)
    {
        if (!obs.IsConnected) return null;

        string request = stat switch
        {
            ObsStat.DroppedFrames or ObsStat.Bitrate or ObsStat.StreamTime => "GetStreamStatus",
            ObsStat.RecordTime => "GetRecordStatus",
            _ => "GetStats"
        };
        if (await obs.SendRequestAsync(request, null, ct).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } reply) return null;

        if (request != "GetStats" && !(reply.TryGetProperty("outputActive", out var active) && active.ValueKind == JsonValueKind.True))
        {
            // no number: no limit is reached while nothing runs
            return new LiveReading(LiveReadingState.Ok, "–", null, stat == ObsStat.RecordTime ? null : LocalizationService.Instance.GetString("Live_Offline", "offline"));
        }

        return stat switch
        {
            ObsStat.DroppedFrames => Number(reply, "outputTotalFrames") is { } total && Number(reply, "outputSkippedFrames") is { } lost
                ? Value(total > 0 ? lost / total * 100 : 0, "0.#", "%") : null,
            ObsStat.Bitrate => Number(reply, "outputBytes") is { } bytes && Number(reply, "outputDuration") is { } ms ? Value(Rate(bytes, ms), "0", " kb/s") : null,
            ObsStat.StreamTime or ObsStat.RecordTime => Number(reply, "outputDuration") is { } length
                ? new LiveReading(LiveReadingState.Ok, Clock(TimeSpan.FromMilliseconds(length)), length / 60000) : null,
            ObsStat.Fps => Number(reply, "activeFps") is { } fps ? Value(fps, "0", " FPS") : null,
            ObsStat.Cpu => Number(reply, "cpuUsage") is { } load ? Value(load, "0.#", "%") : null,
            _ => Number(reply, "availableDiskSpace") is { } mb ? Value(mb / 1024, mb < 10 * 1024 ? "0.#" : "0", " GB") : null
        };
    }

    /// <summary>kb/s since the reading before; the average of the whole stream while there is none.</summary>
    private double Rate(double bytes, double ms)
    {
        lock (_lock)
        {
            double rate = ms > 0 ? bytes * 8 / ms : 0;
            if (_sent is { } last && ms >= last.Ms && bytes >= last.Bytes)   // otherwise another stream has begun
            {
                if (ms - last.Ms < 1000) return last.Rate;   // too close together to tell
                rate = (bytes - last.Bytes) * 8 / (ms - last.Ms);
            }
            _sent = (bytes, ms, rate);
            return rate;
        }
    }

    private static LiveReading Value(double value, string format, string unit) =>
        new(LiveReadingState.Ok, value.ToString(format, CultureInfo.InvariantCulture) + unit, value);

    private static string Clock(TimeSpan length) =>
        length.TotalHours >= 1 ? $"{(int)length.TotalHours}:{length.Minutes:00}:{length.Seconds:00}" : $"{length.Minutes}:{length.Seconds:00}";

    private static double? Number(JsonElement reply, string name) =>
        reply.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.GetDouble() is var number && double.IsFinite(number)
            ? Math.Max(0, number) : null;
}
