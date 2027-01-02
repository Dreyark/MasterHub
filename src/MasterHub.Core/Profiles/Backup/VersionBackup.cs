using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MasterHub.Core.Profiles.Backup;

/// <summary>The backups that hold the last state of a version, taken when another version starts for the first time (T-32).</summary>
public static partial class VersionBackup
{
    private const string Prefix = "last-state-of-";
    private const string UnknownVersion = "earlier";

    /// <summary>So many of them are kept however many other backups there are: they are the way back.</summary>
    public const int AlwaysKept = 3;

    [GeneratedRegex(@"\A\d{1,5}(\.\d{1,5}){1,3}\z")]
    private static partial Regex VersionText();

    [GeneratedRegex(@"\Alast-state-of-(\d{1,5}(?:-\d{1,5}){1,3})\z")]
    private static partial Regex ReasonText();

    /// <summary>The reason a backup is stored under; a folder name of the backups has no dots.</summary>
    public static string ReasonFor(string version) => Prefix + (VersionText().IsMatch(version) ? version.Replace('.', '-') : UnknownVersion);

    public static bool Is(BackupInfo backup) => backup.Reason.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The version whose state it is; <c>null</c> when it is not known or this is another kind of backup.</summary>
    public static string? VersionOf(string reason) => ReasonText().Match(reason) is { Success: true } match ? match.Groups[1].Value.Replace('-', '.') : null;

    /// <summary>The newest of these backups, or <c>null</c>.</summary>
    public static BackupInfo? Newest(IEnumerable<BackupInfo> backups) => backups.Where(Is).OrderByDescending(b => b.CreatedLocal).FirstOrDefault();
}
