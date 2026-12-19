using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MasterHub.Core.Devices;

/// <summary>Why the guard did or did not start MasterHub again.</summary>
public enum RestartVerdict
{
    Restart = 0,
    /// <summary>The app said it was leaving on purpose.</summary>
    CleanExit = 1,
    /// <summary>It ended some other way (Task Manager "End task", a script): that was somebody's decision, not a crash.</summary>
    NotACrash = 2,
    /// <summary>Windows is shutting down or logging off.</summary>
    WindowsShuttingDown = 3,
    /// <summary>Already restarted <see cref="CrashGuardPolicy.MaxRestarts"/> times lately: a crash loop is not made worse.</summary>
    TooManyRestarts = 4,
    /// <summary>"Restart after a crash" is switched off in Settings.</summary>
    Disabled = 5
}

/// <summary>
/// The rules of the crash guard (T-35 #6). The firmware has no watchdog, so after a crash the keys and the dial would show the last
/// picture for hours; the guard process hands the deck back (extinguishes it) and, when the end really was a crash, starts MasterHub
/// again in the tray – at most <see cref="MaxRestarts"/> times in <see cref="Window"/>. Pure logic, no process or file access.
/// </summary>
public static class CrashGuardPolicy
{
    public const int MaxRestarts = 3;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>The time the deck is left alone after the hand-back before the new instance opens it.</summary>
    public static readonly TimeSpan SettleBeforeRestart = TimeSpan.FromSeconds(3);

    private const uint ClrUnhandledException = 0xE0434352;
    private const uint ControlCExit = 0xC000013A;   // what Windows gives a process at log-off / shutdown

    /// <summary>
    /// True for the exit codes of a real crash: an unhandled .NET exception, or a Windows exception status (access violation,
    /// stack overflow, …). A normal exit (0), "End task" / <c>taskkill /f</c> (1) and log-off are not crashes.
    /// </summary>
    public static bool IsCrashExit(int exitCode)
    {
        uint code = unchecked((uint)exitCode);
        return code == ClrUnhandledException || (code >= 0xC0000000 && code <= 0xCFFFFFFF && code != ControlCExit);
    }

    public static RestartVerdict Decide(bool cleanExit, int? exitCode, bool windowsShuttingDown, IReadOnlyCollection<DateTime> restartsUtc, DateTime nowUtc, bool restartEnabled = true)
    {
        if (cleanExit) return RestartVerdict.CleanExit;
        if (windowsShuttingDown) return RestartVerdict.WindowsShuttingDown;
        if (exitCode is not int code || !IsCrashExit(code)) return RestartVerdict.NotACrash;
        if (!restartEnabled) return RestartVerdict.Disabled;
        if (restartsUtc.Count(t => nowUtc - t < Window && t <= nowUtc.AddMinutes(1)) >= MaxRestarts) return RestartVerdict.TooManyRestarts;
        return RestartVerdict.Restart;
    }
}

/// <summary>When the guard started MasterHub again (<c>restarts.json</c>), kept across guard processes so the cap holds.</summary>
public sealed class RestartHistory
{
    private readonly string _path;

    public RestartHistory(string? path = null) =>
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub", "restarts.json");

    /// <summary>The restarts within the window that ends at <paramref name="nowUtc"/>.</summary>
    public IReadOnlyList<DateTime> Recent(DateTime nowUtc) => Read().Where(t => nowUtc - t < CrashGuardPolicy.Window).ToList();

    public void Add(DateTime nowUtc)
    {
        var keep = Recent(nowUtc).Append(nowUtc).TakeLast(20).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(keep));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"[CrashGuard] restart history not saved: {ex.GetType().Name}");
        }
    }

    private List<DateTime> Read()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<List<DateTime>>(File.ReadAllText(_path)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new List<DateTime>();   // an unreadable history is an empty one
        }
    }
}

/// <summary>
/// Reads the "restart after a crash" switch straight from <c>settings.json</c>. The crash guard is a small process of its own that must not
/// load the profile service (and its secrets) just to look at one flag; a missing, damaged or older file means "on", the default.
/// </summary>
public static class CrashGuardSettings
{
    public static bool IsRestartEnabled(string? settingsPath = null)
    {
        string path = settingsPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub", "settings.json");
        try
        {
            if (!File.Exists(path)) return true;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return true;

            foreach (var section in doc.RootElement.EnumerateObject())
            {
                if (!section.NameEquals("AppSettings") && !string.Equals(section.Name, "appSettings", StringComparison.OrdinalIgnoreCase)) continue;
                if (section.Value.ValueKind != JsonValueKind.Object) return true;
                foreach (var field in section.Value.EnumerateObject())
                    if (string.Equals(field.Name, "RestartAfterCrash", StringComparison.OrdinalIgnoreCase))
                        return field.Value.ValueKind != JsonValueKind.False;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return true;
        }
    }
}
