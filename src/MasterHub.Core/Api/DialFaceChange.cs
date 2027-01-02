using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Api;

/// <summary>One of the screens behind the first one (T-19).</summary>
public sealed class DialFaceChange
{
    /// <summary><c>image</c>, <c>clock</c> or <c>liveValue</c>.</summary>
    public string? Face { get; set; }

    public LiveValueChange? LiveValue { get; set; }
}

/// <summary>
/// The live value of a key or of the dial, in a change from outside (T-11). It replaces the one before as a whole. What it cannot name:
/// a command to run, a stored token and what a press opens – those stay with the user in the Studio.
/// </summary>
public sealed class LiveValueChange
{
    /// <summary><c>webAddress</c>, <c>calendarNext</c>, <c>weather</c>, <c>homeAssistant</c>, <c>mouseBattery</c>, <c>twitchViewers</c>, <c>kickViewers</c>, <c>youTubeViewers</c>, <c>obs</c> or <c>computer</c>.</summary>
    public string? Source { get; set; }

    /// <summary>The address of <c>webAddress</c> (text or JSON) or of the calendar (ICS).</summary>
    public string? Url { get; set; }

    /// <summary>Where the value is in the JSON answer, e.g. <c>data.items.0.price</c>.</summary>
    public string? JsonPath { get; set; }

    public string? City { get; set; }
    public string? EntityId { get; set; }

    /// <summary>The channel whose viewers are counted; left out = the user's own (YouTube: the one in the settings).</summary>
    public string? Channel { get; set; }

    /// <summary>What is shown about OBS: <c>droppedFrames</c>, <c>bitrate</c>, <c>streamTime</c>, <c>recordTime</c>, <c>fps</c>, <c>cpu</c> or <c>freeSpace</c>.</summary>
    public string? ObsStat { get; set; }

    /// <summary>What is shown about this computer: a name of <see cref="Monitoring.PcStat"/>, e.g. <c>cpuLoad</c>.</summary>
    public string? PcStat { get; set; }

    /// <summary>A drive letter for <c>driveUsed</c> and <c>driveFree</c>; left out = the drive Windows is on.</summary>
    public string? Drive { get; set; }

    public int? RefreshSeconds { get; set; }

    /// <summary>Text before and after the value, e.g. a currency.</summary>
    public string? Before { get; set; }
    public string? After { get; set; }

    public int? Decimals { get; set; }

    /// <summary>The value at which the ring of the dial is full.</summary>
    public double? Maximum { get; set; }

    /// <summary>What the value is, under it on the dial. A key has its title.</summary>
    public string? Caption { get; set; }

    public double? WarnAt { get; set; }
    public double? AlertAt { get; set; }

    /// <summary><c>higher</c> (default) or <c>lower</c>: which side of the limits is the bad one.</summary>
    public string? Worse { get; set; }

    /// <summary>The settings after this (validated) change. A stored token goes on being used only for the very same address.</summary>
    /// <param name="before">What the key or the dial showed until now.</param>
    internal LiveValueSettings ToSettings(params IEnumerable<LiveValueSettings?> before)
    {
        var made = new LiveValueSettings
        {
            Kind = Enum.Parse<LiveValueSourceKind>(Source!, ignoreCase: true),
            Url = Url?.Trim() ?? "",
            JsonPath = JsonPath?.Trim() ?? "",
            City = City?.Trim() ?? "",
            EntityId = EntityId?.Trim() ?? "",
            Channel = Channel?.Trim() ?? "",
            Before = Before ?? "",
            After = After ?? "",
            Caption = Caption?.Trim() ?? "",
            Maximum = Maximum,
            WarnAt = WarnAt,
            AlertAt = AlertAt
        };
        if (made.Kind == LiveValueSourceKind.Obs) made.ObsStat = Enum.Parse<ObsStat>(ObsStat!, ignoreCase: true);
        if (made.Kind == LiveValueSourceKind.Computer) (made.PcStat, made.Drive) = (Enum.Parse<PcStat>(PcStat!, ignoreCase: true), Drive?.Trim() ?? "");
        made.RefreshSeconds = LiveValueSettings.DefaultRefreshOf(made.Kind, made.PcStat);
        if (RefreshSeconds is { } seconds) made.RefreshSeconds = seconds;
        if (Decimals is { } decimals) made.Decimals = decimals;
        if (Worse != null) made.Worse = Enum.Parse<WorseWhen>(Worse, ignoreCase: true);
        var same = made.Url.Length == 0 ? null : before.FirstOrDefault(b => b != null && b.Kind == made.Kind && string.Equals(b.Url, made.Url, StringComparison.Ordinal));
        made.TokenName = same?.TokenName ?? "";
        return made;
    }
}

public static partial class ProfileValidator
{
    private const int MaxLiveText = 16, MaxLiveCaption = 24, MaxLiveUrl = 2048;

    [GeneratedRegex(@"^[a-z0-9_]+\.[a-z0-9_]+$")]
    private static partial Regex EntityIdRegex();

    [GeneratedRegex(@"^@?[\w.\-]{1,100}$")]
    private static partial Regex ChannelRegex();

    /// <summary>Something only the dial has.</summary>
    private static bool SetsDialScreen(ControlChange c) => c.Face != null || c.ShowTimers != null || c.MoreFaces != null;

    private static bool SetsFace(ControlChange c) => SetsDialScreen(c) || c.LiveValue != null;

    private static string? WidgetOf(string? face, LiveValueChange? live) => (face ?? (live != null ? "livevalue" : null))?.Trim().ToLowerInvariant() switch
    {
        "image" => DialWidgets.Image,
        "clock" => DialWidgets.Clock,
        "livevalue" => DialWidgets.LiveValue,
        _ => null
    };

    private static void ValidateFaces(ControlChange c, string at, AssistantLimits? limits, ValidationResult result)
    {
        ValidateFace(c.Face, c.LiveValue, at, limits, result);
        if (c.MoreFaces is not { } more) return;

        if (more.Count > DialAssignmentModel.MaxMoreFaces) result.Errors.Add($"{at}.moreFaces: at most {DialAssignmentModel.MaxMoreFaces} screens stand behind the first one.");
        for (int i = 0; i < more.Count; i++)
        {
            string where = $"{at}.moreFaces[{i}]";
            if (more[i] is not { } one || (one.Face == null && one.LiveValue == null)) result.Errors.Add($"{where}.face is required (image, clock or liveValue).");
            else ValidateFace(one.Face, one.LiveValue, where, limits, result);
        }
    }

    private static void ValidateFace(string? face, LiveValueChange? live, string at, AssistantLimits? limits, ValidationResult result)
    {
        string? widget = WidgetOf(face, live);
        if (face != null && widget == null) result.Errors.Add($"{at}.face '{face}' is not known (image, clock or liveValue).");
        if (widget == DialWidgets.LiveValue && live == null) result.Errors.Add($"{at}.liveValue (what to show) is required for the face 'liveValue'.");
        if (live == null) return;

        if (face != null && widget != DialWidgets.LiveValue) result.Errors.Add($"{at}.liveValue goes with the face 'liveValue', not with '{face}'.");
        ValidateLiveValue(live, $"{at}.liveValue", limits, result);
        if (live.Caption?.Length > MaxLiveCaption) result.Errors.Add($"{at}.liveValue.caption takes {MaxLiveCaption} characters at most.");
    }

    /// <summary>A live value on a key: it is what the tap of the key does, so it goes with no other action.</summary>
    private static void ValidateKeyLiveValue(ControlChange c, string at, AssistantLimits? limits, ValidationResult result)
    {
        if (c.LiveValue is not { } live) return;

        if (c.Clear) result.Errors.Add($"{at}: 'clear' cannot be combined with 'liveValue'.");
        else if (ParseControl(c.Control) is not { Gesture: KeyGesture.Press }) result.Errors.Add($"{at}.liveValue belongs to the key itself; use 'keys.N' instead of '{c.Control}'.");
        else if (!string.Equals(c.KeyAction?.Trim(), nameof(DeckActionType.LiveValue), StringComparison.OrdinalIgnoreCase))
            result.Errors.Add($"{at}.liveValue goes with the action LiveValue, not with '{c.Action}'; leave out 'action'.");
        if (!string.IsNullOrEmpty(live.Caption)) result.Errors.Add($"{at}.liveValue.caption is for the dial; a key has its title.");
        ValidateLiveValue(live, $"{at}.liveValue", limits, result);
    }

    private static void ValidateLiveValue(LiveValueChange live, string at, AssistantLimits? limits, ValidationResult result)
    {
        if (!TryName<LiveValueSourceKind>(live.Source, out var kind) || kind is LiveValueSourceKind.None or LiveValueSourceKind.Command)
        {
            result.Errors.Add($"{at}.source '{live.Source}' is not known (webAddress, calendarNext, weather, homeAssistant, mouseBattery, twitchViewers, kickViewers, youTubeViewers, obs or computer)." +
                              (kind == LiveValueSourceKind.Command ? " The output of a command can only be set up in the Studio." : ""));
            return;
        }

        bool web = kind is LiveValueSourceKind.WebAddress or LiveValueSourceKind.CalendarNext;
        if (web && !IsWebAddress(live.Url, calendar: kind == LiveValueSourceKind.CalendarNext))
            result.Errors.Add($"{at}.url must be a full http or https address.");
        if (web && limits is { MorePower: false })
        {
            result.Errors.Add($"{at}: an assistant may not make the app call an address again and again. " +
                              "Use weather, homeAssistant or mouseBattery instead, or ask the user to switch on \"more power\".");
        }
        if (!web && !string.IsNullOrEmpty(live.Url)) result.Errors.Add($"{at}.url belongs to webAddress and calendarNext, not to {live.Source}.");
        if (kind != LiveValueSourceKind.WebAddress && !string.IsNullOrEmpty(live.JsonPath)) result.Errors.Add($"{at}.jsonPath belongs to webAddress.");

        if (kind == LiveValueSourceKind.Weather ? string.IsNullOrWhiteSpace(live.City) || live.City.Length > 100 : !string.IsNullOrEmpty(live.City))
            result.Errors.Add($"{at}.city is the name of a city, for the source weather only.");
        if (kind == LiveValueSourceKind.HomeAssistant ? !EntityIdRegex().IsMatch(live.EntityId?.Trim() ?? "") : !string.IsNullOrEmpty(live.EntityId))
            result.Errors.Add($"{at}.entityId is an entity such as 'sensor.living_room', for the source homeAssistant only.");

        bool viewers = kind is LiveValueSourceKind.TwitchViewers or LiveValueSourceKind.KickViewers or LiveValueSourceKind.YouTubeViewers;
        if (!string.IsNullOrWhiteSpace(live.Channel) && !(viewers && ChannelRegex().IsMatch(live.Channel.Trim())))
            result.Errors.Add($"{at}.channel is the name of a channel, for the viewers sources only.");

        if (kind == LiveValueSourceKind.Obs ? !TryName<ObsStat>(live.ObsStat, out _) : !string.IsNullOrEmpty(live.ObsStat))
            result.Errors.Add($"{at}.obsStat is droppedFrames, bitrate, streamTime, recordTime, fps, cpu or freeSpace, for the source obs only.");

        bool pc = kind == LiveValueSourceKind.Computer;
        var pcStat = default(PcStat);
        if (pc ? !TryName(live.PcStat, out pcStat) : !string.IsNullOrEmpty(live.PcStat))
            result.Errors.Add($"{at}.pcStat is one of {string.Join(", ", Enum.GetNames<PcStat>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]))}, for the source computer only.");
        if (!string.IsNullOrWhiteSpace(live.Drive) && !(pc && PcStatReader.TakesDrive(pcStat) && PcStatReader.DriveRoot(live.Drive) != null))
            result.Errors.Add($"{at}.drive is a drive letter such as 'D:', for driveUsed and driveFree only.");

        int shortest = LiveValueSettings.ShortestRefreshOf(kind, pcStat);
        if (live.RefreshSeconds is { } every && (every < shortest || every > 86400)) result.Errors.Add($"{at}.refreshSeconds must be {shortest} … 86400.");
        if (live.Decimals is < -1 or > 4) result.Errors.Add($"{at}.decimals must be 0 … 4, or -1 for the value as it came.");
        if (live.Before?.Length > MaxLiveText || live.After?.Length > MaxLiveText) result.Errors.Add($"{at}: 'before' and 'after' take {MaxLiveText} characters at most.");
        if (live.Maximum is { } most && !(most > 0 && double.IsFinite(most))) result.Errors.Add($"{at}.maximum must be above 0.");
        if (live.Worse != null && !TryName<WorseWhen>(live.Worse, out _)) result.Errors.Add($"{at}.worse is 'higher' or 'lower'.");
    }

    private static bool IsWebAddress(string? url, bool calendar) =>
        url is { Length: > 0 and <= MaxLiveUrl } && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || (calendar && uri.Scheme == "webcal"));

    /// <summary>Told after a write: screens were given, but a turn of the dial does something else.</summary>
    internal static string? UnreachedFaces(DialAssignmentModel dial, IEnumerable<ControlChange> changes) =>
        dial.MoreFaces is { Count: > 0 } && changes.Any(c => c.MoreFaces is { Count: > 0 }) && dial.RotateAction != RollerActionType.DialFaces &&
        !(dial.RotateAction == RollerActionType.Modes && Audio.RollerModes.Parse(dial.RotateModes).Contains(RollerActionType.DialFaces))
            ? $"dial: a turn does {dial.RotateAction}, so it does not go through 'moreFaces'; the turn action DialFaces does." : null;

    private static void ApplyFace(DialAssignmentModel dial, ControlChange c)
    {
        var before = dial.AllLiveValues().ToList();
        if (c.LiveValue != null) dial.LiveValue = c.LiveValue.ToSettings(before);
        if (WidgetOf(c.Face, c.LiveValue) is { } widget) dial.DisplayWidget = widget;
        if (c.MoreFaces is { } more)
        {
            dial.MoreFaces = more.Count == 0 ? null : more.Select(f => new DialFaceModel { Widget = WidgetOf(f.Face, f.LiveValue)!, LiveValue = f.LiveValue?.ToSettings(before) }).ToList();
            // as in the Studio: screens that nothing turns to would never be seen
            if (more.Count > 0 && dial.RotateAction == RollerActionType.None) dial.RotateAction = RollerActionType.DialFaces;
        }
        if (c.ShowTimers is { } timers) dial.ShowTimers = timers;
    }
}
