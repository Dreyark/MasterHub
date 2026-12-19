using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MasterHub.Core.Devices;

namespace MasterHub.Core.Diagnostics;

/// <summary>
/// Takes the personal parts out of a diagnostics report: serial numbers keep their last 4 characters, HID paths and user
/// folders disappear, and everything <see cref="CrashScrubber"/> removes (names, e-mail, tokens, addresses) is removed too.
/// </summary>
public sealed partial class ReportRedactor
{
    private readonly string[] _serials;
    private readonly string? _userName;
    private readonly string? _machineName;
    private readonly string? _profileDir;

    public ReportRedactor(IEnumerable<string> serials, string? userName = null, string? machineName = null, string? profileDir = null)
    {
        _serials = (serials ?? []).Where(s => !string.IsNullOrWhiteSpace(s) && s.Length > 4)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(s => s.Length).ToArray();
        _userName = userName;
        _machineName = machineName;
        _profileDir = profileDir;
    }

    [GeneratedRegex(@"\\\\\?\\hid#[^\s\)\]""']+", RegexOptions.IgnoreCase)]
    private static partial Regex HidPath();

    [GeneratedRegex(@"(?i)\b(SN|S/N|serial)(\s*[:=]?\s+|\s*[:=]\s*)([A-Za-z0-9&_\-]{5,})")]
    private static partial Regex LabelledSerial();

    [GeneratedRegex(@"(?i)\b[A-Z]:[\\/]Users[\\/][^\\/\r\n""'<>|]+")]
    private static partial Regex UserFolder();

    // hosts of public services stay in the "[Network]" lines; anything else may be the user's own server or domain
    private static readonly string[] PublicHosts =
    [
        "spotify.com", "twitch.tv", "kick.com", "googleapis.com", "youtube.com", "google.com", "github.com", "githubusercontent.com",
        "open-meteo.com", "nodejs.org", "discord.com", "pusher.com", "elgato.com", "localhost"
    ];

    [GeneratedRegex(@"(?<host>[^\s,:]+) ×(?<count>\d+)")]
    private static partial Regex HostCount();

    private static string HideOwnHosts(string text) => HostCount().Replace(text, m =>
    {
        string host = m.Groups["host"].Value;
        bool known = PublicHosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
        return (known ? host : "<own host>") + " ×" + m.Groups["count"].Value;
    });

    public static string ShortSerial(string serial) =>
        string.IsNullOrEmpty(serial) ? "" : serial.Length <= 4 ? "…" + serial : "…" + serial[^4..];

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        string result = HidPath().Replace(text, "<hid path>");   // contains the module's instance id
        foreach (string serial in _serials) result = result.Replace(serial, ShortSerial(serial), StringComparison.OrdinalIgnoreCase);
        result = LabelledSerial().Replace(result, m => m.Groups[1].Value + m.Groups[2].Value + ShortSerial(m.Groups[3].Value));
        result = HideOwnHosts(result);
        result = CrashScrubber.Scrub(result, _userName, _machineName, _profileDir);
        return UserFolder().Replace(result, "%USERPROFILE%");   // other accounts than the current one
    }
}
