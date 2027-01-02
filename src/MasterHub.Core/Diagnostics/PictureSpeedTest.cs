using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

/// <summary>What sending one kind of picture took, in milliseconds.</summary>
public readonly record struct PictureTimes(double Median, double Slowest)
{
    public static PictureTimes Of(IEnumerable<double> times)
    {
        var sorted = times.Order().ToArray();
        if (sorted.Length == 0) return default;
        int middle = sorted.Length / 2;
        return new PictureTimes(sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2, sorted[^1]);
    }
}

/// <summary>The same pictures sent the plain way (one part at a time) and the fast way (several at once).</summary>
public sealed record PictureSpeed(PictureTimes KeyPlain, PictureTimes KeyFast, PictureTimes PanelPlain, PictureTimes PanelFast, double SearchMs);

/// <summary>
/// Measures whether sending the parts of a picture several at a time (P-07) is faster on this deck. Both ways take turns, and which one goes
/// first changes every round, so that a slow moment of the PC hits both. Nothing is stored in the module.
/// </summary>
public static class PictureSpeedTest
{
    public const int Rounds = 20;
    private const int KeysPerRound = 5;
    private const MasterHubModuleType Keys = MasterHubModuleType.KeyDeck15;

    /// <returns><c>null</c> when the keys could not be taken, went away or refused a picture.</returns>
    public static async Task<PictureSpeed?> RunAsync(IDiagnosticsHardware hardware, Action<int>? onRound = null, CancellationToken ct = default,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        delay ??= static (time, token) => Task.Delay(time, token);

        using var picture = KeyPositionTest.DrawPicture();
        byte[] panel = KeyPositionTest.Encode(picture);
        var keys = KeyPositionTest.CutKeys(picture, Rendering.KeyLayout.Current);
        List<double>[] keyTimes = [new(), new()], panelTimes = [new(), new()];
        try
        {
            for (int round = 0; round < Rounds; round++)
            {
                onRound?.Invoke(round + 1);
                foreach (int way in round % 2 == 0 ? new[] { 0, 1 } : [1, 0])
                {
                    if (Send(hardware, -1, panel, way == 1, ct) is not { } whole) return null;
                    panelTimes[way].Add(whole);
                    for (int i = 0; i < KeysPerRound; i++)
                    {
                        int key = (round * KeysPerRound + i) % keys.Length;
                        if (Send(hardware, key, keys[key], way == 1, ct) is not { } one) return null;
                        keyTimes[way].Add(one);
                    }
                    await delay(TimeSpan.FromMilliseconds(60), ct).ConfigureAwait(false);   // the module draws what it got
                }
            }
            var search = PictureTimes.Of(Enumerable.Range(0, 5).Select(_ => hardware.MeasureModuleSearch().TotalMilliseconds));
            return new PictureSpeed(PictureTimes.Of(keyTimes[0]), PictureTimes.Of(keyTimes[1]), PictureTimes.Of(panelTimes[0]), PictureTimes.Of(panelTimes[1]), search.Median);
        }
        finally
        {
            hardware.ReleaseModule(Keys);
        }
    }

    private static double? Send(IDiagnosticsHardware hardware, int key, byte[] jpeg, bool fast, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!hardware.HoldModule(Keys)) return null;
        long start = Stopwatch.GetTimestamp();
        return hardware.ShowTestPicture(key, jpeg, fast) == 0 ? Stopwatch.GetElapsedTime(start).TotalMilliseconds : null;
    }
}
