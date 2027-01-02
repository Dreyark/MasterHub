using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;

namespace MasterHub.Cli;

/// <summary><c>timer</c> and <c>when</c>: a timer on a key (T-13) and how a key looks while something holds (T-12).</summary>
public sealed partial class CliRunner
{
    private static readonly HashSet<string> TimerOptions = new(StringComparer.OrdinalIgnoreCase)
        { "work", "break", "long-break", "rounds", "auto", "blink", "ring", "clock", "label", "color", "page", "profile" };
    private static readonly HashSet<string> WhenOptions = new(StringComparer.OrdinalIgnoreCase) { "color", "text-color", "label", "subtitle", "page", "profile" };

    private const string TimerUsage = "Usage: masterhub-cli timer <1-15> <countdown LENGTH | pomodoro | stopwatch> [--work MIN] [--break MIN] [--long-break MIN] [--rounds N] [--auto on|off] "
                                      + "[--blink on|off] [--ring on|off] [--clock on|off] [--label TEXT] [--color #rrggbb] [--page N] [--profile NAME]. LENGTH: minutes, M:SS or H:MM:SS.";

    private const string WhenUsage = "Usage: masterhub-cli when <1-15> <cpu N | ram N | gpu N | cpu-temp N | gpu-temp N | music | mic-muted | speakers-muted | app NAME | time HH:MM-HH:MM | waiting | working | done | error | off> "
                                     + "[--color #rrggbb] [--text-color #rrggbb] [--label TEXT] [--subtitle TEXT] [--page N] [--profile NAME]";

    private async Task<int> TimerAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, TimerOptions, NoOptions, error);
        if (args == null) return Failed;

        string? action = args.Positionals.Count > 1 ? args.Positionals[1].ToLowerInvariant() switch
        {
            "countdown" => "TimerCountdown", "pomodoro" => "TimerPomodoro", "stopwatch" => "TimerStopwatch", _ => null
        } : null;
        bool countdown = action == "TimerCountdown";
        if (action == null || args.Positionals.Count != (countdown ? 3 : 2) || !TryKey(args.Positionals[0], out int number)) return Fail(error, TimerUsage);

        int? seconds = countdown ? Length(args.Positionals[2]) : null;
        if (countdown && seconds == null) return Fail(error, $"\"{args.Positionals[2]}\" is not a length: give minutes, M:SS or H:MM:SS.");
        if (!TryNumber(args, "work", out int? work, error) || !TryNumber(args, "break", out int? pause, error) || !TryNumber(args, "long-break", out int? longBreak, error) ||
            !TryNumber(args, "rounds", out int? rounds, error) || !TrySwitch(args, "auto", out bool? auto, error) || !TrySwitch(args, "blink", out bool? blink, error) ||
            !TrySwitch(args, "ring", out bool? ring, error) || !TrySwitch(args, "clock", out bool? clock, error)) return Failed;

        return await ChangeKeyAsync(args, number, new ControlChange
        {
            Action = action,
            Title = args.Value("label"),
            BackgroundColorHex = args.Value("color"),
            Timer = new TimerChange { Seconds = seconds, WorkMinutes = work, BreakMinutes = pause, LongBreakMinutes = longBreak, Rounds = rounds, AutoStart = auto, Blink = blink, Ring = ring, Clock = clock }
        }, "is a timer now", output, error, ct);
    }

    private async Task<int> WhenAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, WhenOptions, NoOptions, error);
        if (args == null) return Failed;

        string word = args.Positionals.Count > 1 ? args.Positionals[1].ToLowerInvariant() : "";
        string? of = args.Positionals.Count > 2 ? args.Positionals[2] : null;
        string? kind = word switch
        {
            "cpu" => "cpuAbove", "ram" => "ramAbove", "gpu" => "gpuAbove", "cpu-temp" => "cpuTempAbove", "gpu-temp" => "gpuTempAbove",
            "music" => "musicPlaying", "mic-muted" => "micMuted", "speakers-muted" => "masterMuted", "app" => "appInFront", "time" => "timeBetween",
            "waiting" => "statusWaiting", "working" => "statusWorking", "done" => "statusDone", "error" => "statusError", _ => null
        };
        bool off = word == "off", limit = kind?.EndsWith("Above", StringComparison.Ordinal) == true;
        if ((kind == null && !off) || args.Positionals.Count > 3 || (limit || word is "app" or "time") != (of != null) || !TryKey(args.Positionals[0], out int number)) return Fail(error, WhenUsage);
        if (off && new[] { "color", "text-color", "label", "subtitle" }.Any(args.Has)) return Fail(error, "\"off\" takes the rules of the key away and changes nothing else.");

        double above = 0;
        if (limit && !double.TryParse(of, NumberStyles.Float, CultureInfo.InvariantCulture, out above)) return Fail(error, $"\"{word}\" needs a number, not \"{of}\".");

        var rule = new LookRuleChange
        {
            When = kind, Above = limit ? above : null, App = word == "app" ? of : null, Time = word == "time" ? of : null,
            BackgroundColorHex = args.Value("color"), TextColorHex = args.Value("text-color"), Title = args.Value("label"), Subtitle = args.Value("subtitle")
        };
        return await ChangeKeyAsync(args, number, new ControlChange { Rules = off ? [] : [rule] }, off ? "has no rules now" : "has this rule now", output, error, ct);
    }

    private async Task<int> ChangeKeyAsync(CliArguments args, int number, ControlChange change, string done, TextWriter output, TextWriter error, CancellationToken ct)
    {
        if (!TryNumber(args, "page", out int? page, error)) return Failed;

        using var client = _connect();
        var target = await TargetProfileAsync(client, args, error, ct);
        if (target == null) return Failed;

        change.Control = $"keys.{number - 1}";
        change.Page = page;
        var result = await client.SetControlsAsync(target.Id, new[] { change }, ct);
        foreach (string warning in result.Warnings ?? new()) error.WriteLine("warning: " + warning);
        output.WriteLine($"Key {number}{(page is > 1 ? $" on page {page}" : "")} of \"{target.Name}\" {done}.");
        return Ok;
    }

    private static bool TryKey(string text, out int number) => int.TryParse(text, out number) && number is >= 1 and <= ProfileValidator.KeyCount;

    /// <summary><c>10</c> = minutes, <c>1:30</c> = minutes and seconds, <c>1:00:00</c> = with hours; the app checks how long a countdown may be.</summary>
    internal static int? Length(string text)
    {
        var parts = text.Split(':');
        if (parts.Length > 3) return null;

        long seconds = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int part) || (i > 0 && part > 59)) return null;
            seconds = seconds * 60 + part;
        }
        if (parts.Length == 1) seconds *= 60;
        return seconds is > 0 and <= int.MaxValue ? (int)seconds : null;
    }
}
