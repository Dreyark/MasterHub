using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;

namespace MasterHub.Cli;

/// <summary><c>dial</c> and <c>live</c>: what the screen of the dial shows, and a live value on a key (T-11). The app checks the values and answers with what is wrong.</summary>
public sealed partial class CliRunner
{
    private static readonly HashSet<string> DialOptions = new(StringComparer.OrdinalIgnoreCase)
        { "path", "refresh", "before", "after", "decimals", "max", "warn", "alert", "worse", "caption", "timers", "color", "brightness", "profile", "drive" };
    private static readonly HashSet<string> LiveKeyOptions = new(StringComparer.OrdinalIgnoreCase)
        { "path", "refresh", "before", "after", "decimals", "warn", "alert", "worse", "label", "color", "page", "profile", "drive" };

    private const string ObsWords = "dropped-frames|bitrate|stream-time|record-time|fps|cpu|free-space";
    private const string PcWords = "cpu-load|cpu-temperature|gpu-load|gpu-temperature|memory-load|memory-used|download|upload|disk-read|disk-write|drive-used|drive-free|fps";

    private const string DialUsage = "Usage: masterhub-cli dial <image | clock | weather CITY | web URL | calendar URL | ha ENTITY | mouse-battery | twitch-viewers [CHANNEL] | kick-viewers [CHANNEL] | youtube-viewers [CHANNEL] | obs " + ObsWords + " | pc " + PcWords + "> [--drive D:] [--path JSONPATH] "
                                     + "[--refresh SECONDS] [--before TEXT] [--after TEXT] [--decimals N] [--max N] [--warn N] [--alert N] [--worse higher|lower] "
                                     + "[--caption TEXT] [--timers on|off] [--color #rrggbb] [--brightness 1-100] [--profile NAME]";

    private static readonly string[] LiveOptions = ["path", "refresh", "before", "after", "decimals", "max", "warn", "alert", "worse", "caption", "drive"];

    private const string LiveUsage = "Usage: masterhub-cli live <1-15> <weather CITY | web URL | calendar URL | ha ENTITY | mouse-battery | twitch-viewers [CHANNEL] | kick-viewers [CHANNEL] | youtube-viewers [CHANNEL] | obs " + ObsWords + " | pc " + PcWords + "> [--drive D:] [--label TEXT] [--path JSONPATH] "
                                     + "[--refresh SECONDS] [--before TEXT] [--after TEXT] [--decimals N] [--warn N] [--alert N] [--worse higher|lower] [--color #rrggbb] [--page N] [--profile NAME]";

    private async Task<int> DialAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, DialOptions, NoOptions, error);
        if (args == null) return Failed;

        string? what = args.Positionals.Count > 0 ? args.Positionals[0].ToLowerInvariant() : null;
        string? of = args.Positionals.Count > 1 ? args.Positionals[1] : null;
        string? source = SourceOf(what);
        bool known = what is null or "image" or "clock" || source != null;
        if (!known || args.Positionals.Count > 2 || !Fits(source, of)) return Fail(error, DialUsage);
        if (what == null && !args.Has("timers") && !args.Has("color") && !args.Has("brightness")) return Fail(error, DialUsage);
        if (source == null && Array.Find(LiveOptions, args.Has) is { } stray) return Fail(error, $"--{stray} belongs to a value (weather, web, calendar, ha, mouse-battery, twitch-viewers, kick-viewers, youtube-viewers, obs, pc).");

        if (!TryLiveValue(args, source, of, out var live, error) || !TryNumber(args, "brightness", out int? brightness, error) ||
            !TrySwitch(args, "timers", out bool? timers, error)) return Failed;

        using var client = _connect();
        var target = await TargetProfileAsync(client, args, error, ct);
        if (target == null) return Failed;

        var change = new ControlChange
        {
            Control = "dial",
            Face = source != null ? "liveValue" : what,
            ShowTimers = timers,
            Color = args.Value("color"),
            Brightness = brightness,
            LiveValue = live
        };
        var result = await client.SetControlsAsync(target.Id, new[] { change }, ct);
        foreach (string warning in result.Warnings ?? new()) error.WriteLine("warning: " + warning);
        output.WriteLine($"The dial of \"{target.Name}\" was updated.");
        return Ok;
    }

    private async Task<int> LiveKeyAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, LiveKeyOptions, NoOptions, error);
        if (args == null) return Failed;

        string? source = SourceOf(args.Positionals.Count > 1 ? args.Positionals[1].ToLowerInvariant() : null);
        string? of = args.Positionals.Count > 2 ? args.Positionals[2] : null;
        if (source == null || args.Positionals.Count > 3 || !Fits(source, of) ||
            !TryKey(args.Positionals[0], out int number)) return Fail(error, LiveUsage);
        if (!TryLiveValue(args, source, of, out var live, error)) return Failed;

        var change = new ControlChange { Title = args.Value("label"), BackgroundColorHex = args.Value("color"), LiveValue = live };
        return await ChangeKeyAsync(args, number, change, "shows a live value now", output, error, ct);
    }

    private static string? SourceOf(string? word) => word switch
    {
        "weather" => "weather", "web" => "webAddress", "calendar" => "calendarNext", "ha" => "homeAssistant", "mouse-battery" => "mouseBattery",
        "twitch-viewers" => "twitchViewers", "kick-viewers" => "kickViewers", "youtube-viewers" => "youTubeViewers", "obs" => "obs", "pc" => "computer", _ => null
    };

    /// <summary>Whether the word after the source is there when it has to be: a city, an address, an entity. Your own channel needs no name.</summary>
    private static bool Fits(string? source, string? of) => source switch
    {
        null or "mouseBattery" => of == null,
        "twitchViewers" or "kickViewers" or "youTubeViewers" => true,
        _ => of != null
    };

    private static bool TryLiveValue(CliArguments args, string? source, string? of, out LiveValueChange? live, TextWriter error)
    {
        live = null;
        if (source == null) return true;
        if (!TryNumber(args, "refresh", out int? refresh, error) || !TryNumber(args, "decimals", out int? decimals, error) || !TryReal(args, "max", out double? most, error) ||
            !TryReal(args, "warn", out double? warn, error) || !TryReal(args, "alert", out double? alert, error)) return false;

        live = new LiveValueChange
        {
            Source = source,
            City = source == "weather" ? of : null,
            Url = source is "webAddress" or "calendarNext" ? of : null,
            EntityId = source == "homeAssistant" ? of : null,
            Channel = source is "twitchViewers" or "kickViewers" or "youTubeViewers" ? of : null,
            ObsStat = source == "obs" ? of?.Replace("-", "") : null,
            PcStat = source == "computer" ? of?.Replace("-", "") : null,
            Drive = args.Value("drive"),
            JsonPath = args.Value("path"),
            RefreshSeconds = refresh,
            Before = args.Value("before"),
            After = args.Value("after"),
            Decimals = decimals,
            Caption = args.Value("caption"),
            Maximum = most,
            WarnAt = warn,
            AlertAt = alert,
            Worse = args.Value("worse")
        };
        return true;
    }

    private static bool TryReal(CliArguments args, string name, out double? value, TextWriter error)
    {
        value = null;
        if (!args.Has(name)) return true;
        if (double.TryParse(args.Value(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
        {
            value = number;
            return true;
        }
        Fail(error, $"--{name} must be a number such as 21.5, not \"{args.Value(name)}\".");
        return false;
    }
}
