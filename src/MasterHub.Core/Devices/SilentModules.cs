using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterHub.Core.Devices;

/// <summary>
/// The modules that are plugged in but do not answer (T-34 #13). They are remembered so that the window can say which one to take off and put
/// back, and so that the search for modules does not knock on a stuck module every two seconds: it tries again after a while, or at once when
/// the module was taken off meanwhile.
/// </summary>
public sealed class SilentModules
{
    /// <summary>How long a silent module is left alone.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly Dictionary<string, (string Name, DateTimeOffset NextTry)> _modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _now;

    public SilentModules(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    /// <summary>The names of the silent modules, for the user.</summary>
    public IReadOnlyList<string> Names
    {
        get { lock (_lock) return _modules.Values.Select(m => m.Name).Distinct().ToList(); }
    }

    public void Add(string serial, string name)
    {
        lock (_lock) _modules[serial ?? ""] = (name, _now() + Pause);
    }

    /// <summary>The name of a silent module; <c>null</c> when the module with this serial number is not silent.</summary>
    public string? NameOf(string serial)
    {
        lock (_lock) return _modules.TryGetValue(serial ?? "", out var module) ? module.Name : null;
    }

    /// <summary>The serial number of the silent module with this name; <c>null</c> when there is none.</summary>
    public string? SerialOf(string name)
    {
        lock (_lock) return _modules.Where(m => m.Value.Name == name).Select(m => m.Key).FirstOrDefault();
    }

    /// <summary>Leaves a silent module alone until it is added again or removed: Windows is restarting it.</summary>
    public void Hold(string serial)
    {
        lock (_lock)
            if (_modules.TryGetValue(serial ?? "", out var module)) _modules[serial ?? ""] = (module.Name, DateTimeOffset.MaxValue);
    }

    /// <summary>The module answered.</summary>
    public void Remove(string serial)
    {
        lock (_lock) _modules.Remove(serial ?? "");
    }

    public void Clear()
    {
        lock (_lock) _modules.Clear();
    }

    /// <summary>False while a silent module is left alone.</summary>
    public bool MayTry(string serial)
    {
        lock (_lock) return !_modules.TryGetValue(serial ?? "", out var module) || _now() >= module.NextTry;
    }

    /// <summary>Forgets the modules that are no longer plugged in. True when there was one.</summary>
    public bool KeepOnly(IEnumerable<string> pluggedIn)
    {
        var present = new HashSet<string>(pluggedIn, StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            var gone = _modules.Keys.Where(serial => !present.Contains(serial)).ToList();
            foreach (string serial in gone) _modules.Remove(serial);
            return gone.Count > 0;
        }
    }
}
