using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using MasterHub.Core.Notices;

namespace MasterHub.Core.Devices;

/// <summary>What the last crash left behind (<c>last-crash.json</c>). Everything in it is already scrubbed, so it can go into a bug report as it is.</summary>
public sealed class CrashReport
{
    public DateTime TimeUtc { get; set; }

    /// <summary>The crash guard started MasterHub again.</summary>
    public bool Restarted { get; set; }

    public int? ExitCode { get; set; }

    /// <summary>The first line of the exception.</summary>
    public string Reason { get; set; } = "";

    /// <summary>The exception with its stack (cut at <see cref="CrashReporter.MaxDetails"/> characters).</summary>
    public string Details { get; set; } = "";

    /// <summary>The last log lines before the end.</summary>
    public List<string> Log { get; set; } = new();

    /// <summary>The banner was shown at the next start.</summary>
    public bool Seen { get; set; }
}

/// <summary>Takes the personal parts out of text that is going into a report: names, paths, addresses and anything that looks like a secret.</summary>
public static partial class CrashScrubber
{
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z0-9.-]+")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=-]{3,}")]
    private static partial Regex AuthScheme();

    [GeneratedRegex(@"(?i)\b(token|password|passwd|secret|api[_-]?key|authorization)(\s*[=:]\s*)([^\s,;""']{3,})")]
    private static partial Regex Credential();

    [GeneratedRegex(@"\b[A-Za-z0-9_\-+/=]{32,}\b")]
    private static partial Regex LongToken();

    [GeneratedRegex(@"(?<![\w.=])(?!127\.0\.0\.1\b|0\.0\.0\.0\b)\d{1,3}(?:\.\d{1,3}){3}(?![\w.])")]
    private static partial Regex Ipv4();

    public static string Scrub(string text, string? userName = null, string? machineName = null, string? profileDir = null)
    {
        if (string.IsNullOrEmpty(text)) return "";

        profileDir ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        userName ??= Environment.UserName;
        machineName ??= Environment.MachineName;

        string result = text;
        if (!string.IsNullOrWhiteSpace(profileDir)) result = result.Replace(profileDir, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        // short names would shred ordinary words, so only names of 3+ characters are replaced
        if (userName.Length >= 3) result = Regex.Replace(result, @"\b" + Regex.Escape(userName) + @"\b", "<user>", RegexOptions.IgnoreCase);
        if (machineName.Length >= 3) result = Regex.Replace(result, @"\b" + Regex.Escape(machineName) + @"\b", "<pc>", RegexOptions.IgnoreCase);

        result = AuthScheme().Replace(result, m => m.Groups[1].Value + " <hidden>");   // "Bearer abc…" before the generic key=value rule
        result = Credential().Replace(result, m => m.Groups[1].Value + m.Groups[2].Value + "<hidden>");
        result = Email().Replace(result, "<email>");
        result = LongToken().Replace(result, "<secret>");
        result = Ipv4().Replace(result, "<ip>");
        return result;
    }
}

/// <summary>Reads and writes <c>last-crash.json</c>.</summary>
public sealed class CrashReportStore
{
    private readonly string _path;

    public CrashReportStore(string? path = null) =>
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub", "last-crash.json");

    public string FilePath => _path;

    public CrashReport? Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<CrashReport>(File.ReadAllText(_path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;   // a damaged report is not worth a second problem
        }
    }

    public void Save(CrashReport report)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"[CrashReport] not saved: {ex.GetType().Name}");
        }
    }

    public void MarkSeen()
    {
        var report = Load();
        if (report == null || report.Seen) return;
        report.Seen = true;
        Save(report);
    }
}

/// <summary>Builds the crash report (T-35 #6) in the dying process, where the exception and the recent log lines still are.</summary>
public static class CrashReporter
{
    public const int MaxDetails = 6000;
    public const int LogLines = 60;
    public const int MaxReason = 200;

    public static CrashReport Build(string exceptionText, IEnumerable<(DateTime At, string Text)> recentLog, DateTime nowUtc,
        string? userName = null, string? machineName = null, string? profileDir = null)
    {
        string scrubbed = CrashScrubber.Scrub(exceptionText ?? "", userName, machineName, profileDir);
        string firstLine = scrubbed.Split('\n', 2)[0].Trim();

        return new CrashReport
        {
            TimeUtc = nowUtc,
            Reason = firstLine.Length > MaxReason ? firstLine[..MaxReason] : firstLine,
            Details = scrubbed.Length > MaxDetails ? scrubbed[..MaxDetails] : scrubbed,
            Log = recentLog.TakeLast(LogLines)
                .Select(l => $"{l.At:HH:mm:ss} {CrashScrubber.Scrub(l.Text, userName, machineName, profileDir)}")
                .ToList()
        };
    }

    /// <summary>Writes the report of an unhandled exception. Never throws: it runs while the process is going down.</summary>
    public static void Write(string exceptionText)
    {
        try
        {
            new CrashReportStore().Save(Build(exceptionText, Diagnostics.AppLog.Recent(), DateTime.UtcNow));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[CrashReport] {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// The guard process, after it saw a crash exit: marks the report of this crash as restarted, or writes a short one when the process
    /// died without a managed exception (access violation, stack overflow) and so left none.
    /// </summary>
    public static void Complete(CrashReportStore store, int exitCode, bool restarted, DateTime nowUtc)
    {
        var report = store.Load();
        if (report == null || report.Seen || nowUtc - report.TimeUtc > TimeSpan.FromMinutes(2))
            report = new CrashReport { TimeUtc = nowUtc, Reason = $"The process ended with exit code 0x{unchecked((uint)exitCode):X8} (no exception was reported)." };

        report.ExitCode = exitCode;
        report.Restarted = restarted;
        store.Save(report);
    }
}

/// <summary>The banner shown once at the next start after a crash.</summary>
public static class CrashReportNotice
{
    /// <returns><c>true</c> when a banner was posted.</returns>
    public static bool ShowIfUnseen(CrashReportStore store, INoticeCenter notices, Func<string, string, string> text)
    {
        var report = store.Load();
        if (report == null || report.Seen) return false;

        string when = report.TimeUtc.ToLocalTime().ToString("g");
        string message = report.Restarted
            ? string.Format(text("Crash_NoticeRestarted", "MasterHub ended unexpectedly at {0} and was started again. A report without personal data is in last-crash.json in the data folder."), when)
            : string.Format(text("Crash_Notice", "MasterHub ended unexpectedly at {0}. A report without personal data is in last-crash.json in the data folder."), when);

        notices.Post(NoticeLevel.Error, message, "crash:" + report.TimeUtc.Ticks);
        store.MarkSeen();
        return true;
    }
}
