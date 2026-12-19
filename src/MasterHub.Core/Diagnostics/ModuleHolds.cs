using System;
using System.Collections.Generic;
using System.Diagnostics;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

/// <summary>
/// Which modules a test holds (T-29). A hold is a lease: whoever tests has to renew it, so a window that was closed or a
/// runner that died never leaves a module stuck on a test colour.
/// </summary>
public sealed class ModuleHolds
{
    public const int LeaseMs = 45_000;

    private readonly object _lock = new();
    private readonly Dictionary<MasterHubModuleType, long> _until = new();
    private readonly Func<long> _nowMs;

    public ModuleHolds(Func<long>? nowMs = null)
    {
        _nowMs = nowMs ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);
    }

    /// <summary>Takes or renews the hold of a module.</summary>
    public void Hold(MasterHubModuleType module)
    {
        lock (_lock) _until[module] = _nowMs() + LeaseMs;
    }

    public void Release(MasterHubModuleType module)
    {
        lock (_lock) _until.Remove(module);
    }

    public void Clear()
    {
        lock (_lock) _until.Clear();
    }

    public bool IsHeld(MasterHubModuleType module)
    {
        lock (_lock)
        {
            if (!_until.TryGetValue(module, out long until)) return false;
            if (_nowMs() < until) return true;
            _until.Remove(module);
            return false;
        }
    }
}
