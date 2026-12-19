using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MasterHub.Core.Apps;

/// <summary>A program that was in front lately (T-01): what the "Link app…" picker offers besides the running and installed ones.</summary>
/// <param name="ProcessName">Process name without extension (what a Smart Profile rule matches).</param>
/// <param name="ExePath">Where the program was seen running, when that could be read.</param>
/// <param name="LastTitle">The window title it had last (empty when only the name was seen).</param>
public sealed record RecentApp(string ProcessName, string? ExePath, string LastTitle, DateTime LastSeenUtc);

/// <summary>
/// Remembers the programs that came to the front, with the path and the last window title (<c>apps.json</c> in the data folder, local only).
/// It starts <b>no watching of its own</b>: it is fed by what already looks at the foreground window (Smart Profiles while a rule
/// exists, the usage counter while the assistant is on), so a user with neither gets nothing recorded.
/// </summary>
public interface IRecentAppsService : IDisposable
{
    /// <summary>The remembered programs, the most recent first.</summary>
    IReadOnlyList<RecentApp> Recent { get; }

    /// <summary>A program came to the front (the title may be empty).</summary>
    void Record(string processName, string windowTitle);

    /// <summary>Writes the list now (it is also written at most every 2 minutes while recording).</summary>
    void Flush();

    /// <summary>Forgets everything.</summary>
    void Clear();
}

/// <inheritdoc cref="IRecentAppsService"/>
public sealed class RecentAppsService : IRecentAppsService
{
    public const int Max = 40;
    public const int MaxTitle = 120;
    public static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(2);

    private readonly string _path;
    private readonly Func<DateTime> _now;
    private readonly Func<string, string?> _findExe;
    private readonly object _lock = new();
    private readonly List<RecentApp> _items;
    private DateTime _lastSave = DateTime.MinValue;
    private bool _dirty;
    private bool _disposed;

    /// <param name="path">The file (default <c>%APPDATA%\MasterHub\apps.json</c>).</param>
    /// <param name="findExe">Looks the path of a running program up by its process name (tests give a fake).</param>
    public RecentAppsService(string? path = null, Func<DateTime>? now = null, Func<string, string?>? findExe = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub", "apps.json");
        _now = now ?? (() => DateTime.UtcNow);
        _findExe = findExe ?? FindRunningExe;
        _items = Load();
    }

    public IReadOnlyList<RecentApp> Recent
    {
        get { lock (_lock) return _items.OrderByDescending(i => i.LastSeenUtc).ToList(); }
    }

    public void Record(string processName, string windowTitle)
    {
        string name = Path.GetFileNameWithoutExtension((processName ?? "").Trim());
        if (name.Length == 0 || name.Length > 100) return;
        if (string.Equals(name, Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? ""), StringComparison.OrdinalIgnoreCase)) return; // never ourselves

        string title = (windowTitle ?? "").Trim();
        if (title.Length > MaxTitle) title = title[..MaxTitle];

        var now = _now();
        bool save;
        lock (_lock)
        {
            if (_disposed) return;

            int at = _items.FindIndex(i => string.Equals(i.ProcessName, name, StringComparison.OrdinalIgnoreCase));
            var old = at >= 0 ? _items[at] : null;
            // the path is looked up once for a program that is new (or had none); a name-only sighting keeps the last title
            string? exe = old?.ExePath ?? SafeFindExe(name);
            var item = new RecentApp(name, exe, title.Length > 0 ? title : old?.LastTitle ?? "", now);
            if (at >= 0) _items[at] = item; else _items.Add(item);

            if (_items.Count > Max)
                foreach (var drop in _items.OrderBy(i => i.LastSeenUtc).Take(_items.Count - Max).ToList()) _items.Remove(drop);

            _dirty = true;
            save = now - _lastSave >= SaveEvery;
        }

        if (save) Flush();
    }

    public void Flush()
    {
        List<RecentApp> copy;
        lock (_lock)
        {
            if (!_dirty) return;
            copy = _items.ToList();
            _dirty = false;
            _lastSave = _now();
        }
        Write(copy);
    }

    public void Clear()
    {
        lock (_lock) { _items.Clear(); _dirty = false; _lastSave = _now(); }
        Write(new List<RecentApp>());
    }

    public void Dispose()
    {
        Flush();
        lock (_lock) { _disposed = true; }
    }

    private string? SafeFindExe(string name)
    {
        try { return _findExe(name); }
        catch (Exception ex) { Diagnostics.AppLog.Write($"[RecentApps] path of '{name}' not read: {ex.GetType().Name}"); return null; }
    }

    private static string? FindRunningExe(string name)
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try { return process.MainModule?.FileName; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* protected process: try the next one */ }
            }
        }
        return null;
    }

    private List<RecentApp> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<RecentApp>();
            var list = JsonSerializer.Deserialize<List<RecentApp>>(File.ReadAllText(_path));
            return (list ?? new()).Where(i => !string.IsNullOrWhiteSpace(i.ProcessName)).OrderByDescending(i => i.LastSeenUtc).Take(Max).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Diagnostics.AppLog.Write($"[RecentApps] list not read: {ex.GetType().Name}");   // a damaged list only means starting again
            return new List<RecentApp>();
        }
    }

    private void Write(List<RecentApp> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(items));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.AppLog.Write($"[RecentApps] list not saved: {ex.GetType().Name}");
        }
    }
}
