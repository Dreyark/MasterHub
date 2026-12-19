using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MasterHub.Core.Audio;

/// <summary>
/// Process id → process name, remembered for a few seconds. Looking a process up is expensive and the volume code does
/// it for every audio session on every fader tick. The lifetime is short because Windows reuses process ids.
/// </summary>
internal sealed class ProcessNameCache
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private readonly Dictionary<int, (string Name, long At)> _names = new();
    private readonly Func<int, string> _lookup;
    private readonly TimeProvider _time;

    public ProcessNameCache(Func<int, string>? lookup = null, TimeProvider? time = null)
    {
        _lookup = lookup ?? LookUp;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The name of the process, or "" when there is no such process.</summary>
    public string Get(int pid)
    {
        long now = _time.GetTimestamp();
        lock (_lock)
        {
            if (_names.TryGetValue(pid, out var known) && _time.GetElapsedTime(known.At, now) < Lifetime) return known.Name;
            if (_names.Count >= 256) _names.Clear();   // ended processes must not pile up
            string name = _lookup(pid);
            _names[pid] = (name, now);
            return name;
        }
    }

    private static string LookUp(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "";
        }
    }
}
