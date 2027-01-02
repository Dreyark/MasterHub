using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Looks;
using MasterHub.Core.Timers;

namespace MasterHub.Core.Api;

/// <summary>One "When" rule (T-12): a condition and what it changes while it holds. A knob and the dial only take the colour.</summary>
public sealed class LookRuleChange
{
    /// <summary>The name of a condition: <c>cpuAbove</c>, <c>micMuted</c>, <c>appInFront</c>, <c>timeBetween</c> …</summary>
    public string? When { get; set; }

    /// <summary>The limit of cpuAbove, ramAbove, gpuAbove (percent), cpuTempAbove and gpuTempAbove (°C).</summary>
    public double? Above { get; set; }

    /// <summary>The program of appInFront, e.g. <c>obs64</c>.</summary>
    public string? App { get; set; }

    /// <summary>The hours of timeBetween, <c>HH:MM-HH:MM</c>; they may run over midnight.</summary>
    public string? Time { get; set; }

    public string? BackgroundColorHex { get; set; }
    public string? TextColorHex { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }

    internal KeyLookRule ToRule()
    {
        var condition = new KeyLookCondition { Kind = Enum.Parse<LookConditionKind>(When!, ignoreCase: true), Text = (App ?? Time ?? "").Trim() };
        if (Above is { } limit) condition.Threshold = limit;
        return new KeyLookRule { When = condition, BackgroundColorHex = Set(BackgroundColorHex), TextColorHex = Set(TextColorHex), Title = Set(Title), Subtitle = Set(Subtitle) };
    }

    private static string? Set(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>How a timer key is set up (T-13); what is left out stays as it is. The end sound is a file on this PC, so it is picked in the Studio.</summary>
public sealed class TimerChange
{
    /// <summary>The length of a countdown.</summary>
    public int? Seconds { get; set; }

    public int? WorkMinutes { get; set; }
    public int? BreakMinutes { get; set; }
    public int? LongBreakMinutes { get; set; }

    /// <summary>A long break comes after this many work phases.</summary>
    public int? Rounds { get; set; }

    /// <summary>The next Pomodoro phase starts without a press.</summary>
    public bool? AutoStart { get; set; }

    /// <summary>The key blinks red when the time is up.</summary>
    public bool? Blink { get; set; }

    /// <summary>A line around the key shows the time left.</summary>
    public bool? Ring { get; set; }

    /// <summary>A clock face in place of the title.</summary>
    public bool? Clock { get; set; }

    internal TimerSettings ApplyTo(TimerSettings? before)
    {
        var made = before?.Clone() ?? new TimerSettings();
        made.TotalSeconds = Seconds ?? made.TotalSeconds;
        made.WorkMinutes = WorkMinutes ?? made.WorkMinutes;
        made.BreakMinutes = BreakMinutes ?? made.BreakMinutes;
        made.LongBreakMinutes = LongBreakMinutes ?? made.LongBreakMinutes;
        made.RoundsBeforeLongBreak = Rounds ?? made.RoundsBeforeLongBreak;
        made.AutoStartNextPhase = AutoStart ?? made.AutoStartNextPhase;
        made.BlinkOnExpiry = Blink ?? made.BlinkOnExpiry;
        made.ShowRing = Ring ?? made.ShowRing;
        made.ShowClock = Clock ?? made.ShowClock;
        return made.Normalize();
    }
}

public static partial class ProfileValidator
{
    public const int MaxRules = 8;
    private const int MaxTimerMinutes = 600, MaxRounds = 20, MaxAppName = 100;

    private static void ValidateRules(ControlChange c, string at, ValidationResult result)
    {
        if (c.Rules is not { } rules) return;

        bool key = ParseControl(c.Control) is { Gesture: Actions.KeyGesture.Press };
        bool light = ParseOtherControl(c.Control) is { Kind: ControlKind.Knob or ControlKind.Dial, Part: ControlPart.Main };
        if (!key && !light)
        {
            result.Errors.Add($"{at}.rules belong to a key (keys.N), a knob or the dial, not to '{c.Control}'.");
            return;
        }
        if (rules.Count > MaxRules) result.Errors.Add($"{at}.rules: at most {MaxRules} on one control.");
        for (int i = 0; i < rules.Count; i++) ValidateRule(rules[i], key, $"{at}.rules[{i}]", result);
    }

    private static void ValidateRule(LookRuleChange? rule, bool key, string at, ValidationResult result)
    {
        if (!TryName<LookConditionKind>(rule?.When, out var kind) || kind == LookConditionKind.None)
        {
            string known = string.Join(", ", Enum.GetNames<LookConditionKind>().Skip(1).Select(n => char.ToLowerInvariant(n[0]) + n[1..]));
            result.Errors.Add($"{at}.when '{rule?.When}' is not a condition ({known}).");
            return;
        }

        bool measured = kind is >= LookConditionKind.CpuAbove and <= LookConditionKind.GpuTempAbove;
        if (measured ? rule!.Above is not (>= 0 and <= 200) : rule!.Above != null)
            result.Errors.Add(measured ? $"{at}.above is required for {rule.When}: 0 … 200." : $"{at}.above does not belong to {rule.When}.");
        if (kind == LookConditionKind.AppInFront ? string.IsNullOrWhiteSpace(rule.App) || rule.App.Length > MaxAppName : !string.IsNullOrEmpty(rule.App))
            result.Errors.Add($"{at}.app is the name of a program such as 'obs64', for appInFront only.");
        if (kind == LookConditionKind.TimeBetween ? !KeyLookEvaluator.IsTimeRange(rule.Time) : !string.IsNullOrEmpty(rule.Time))
            result.Errors.Add($"{at}.time is HH:MM-HH:MM such as '22:00-06:00', for timeBetween only.");

        ValidateColor(rule.BackgroundColorHex, $"{at}.backgroundColorHex", result);
        ValidateColor(rule.TextColorHex, $"{at}.textColorHex", result);
        ValidateText(rule.Title, $"{at}.title", result);
        ValidateText(rule.Subtitle, $"{at}.subtitle", result);

        bool colours = !string.IsNullOrEmpty(rule.BackgroundColorHex);
        bool more = !string.IsNullOrEmpty(rule.TextColorHex) || !string.IsNullOrWhiteSpace(rule.Title) || !string.IsNullOrWhiteSpace(rule.Subtitle);
        if (key && !colours && !more) result.Errors.Add($"{at} changes nothing: give backgroundColorHex, textColorHex, title or subtitle.");
        if (!key && (!colours || more)) result.Errors.Add($"{at}: a knob and the dial take backgroundColorHex and nothing else.");
    }

    private static void ValidateTimer(ControlChange c, string at, ValidationResult result)
    {
        if (c.Timer is not { } timer) return;

        if (ParseControl(c.Control) is not { Gesture: Actions.KeyGesture.Press } || !TryName<DeckActionType>(c.Action, out var action) ||
            action is not (DeckActionType.TimerCountdown or DeckActionType.TimerPomodoro or DeckActionType.TimerStopwatch))
        {
            result.Errors.Add($"{at}.timer goes on keys.N together with the action TimerCountdown, TimerPomodoro or TimerStopwatch.");
            return;
        }

        if (action == DeckActionType.TimerCountdown ? timer.Seconds is < 1 or > TimerSettings.MaxSeconds : timer.Seconds != null)
            result.Errors.Add($"{at}.timer.seconds is the length of a TimerCountdown, 1 … {TimerSettings.MaxSeconds}.");
        bool phases = timer.WorkMinutes != null || timer.BreakMinutes != null || timer.LongBreakMinutes != null || timer.Rounds != null || timer.AutoStart != null;
        if (phases && action != DeckActionType.TimerPomodoro)
            result.Errors.Add($"{at}.timer: workMinutes, breakMinutes, longBreakMinutes, rounds and autoStart belong to TimerPomodoro.");
        foreach (var (name, minutes) in new[] { ("workMinutes", timer.WorkMinutes), ("breakMinutes", timer.BreakMinutes), ("longBreakMinutes", timer.LongBreakMinutes) })
            if (minutes is < 1 or > MaxTimerMinutes) result.Errors.Add($"{at}.timer.{name} must be 1 … {MaxTimerMinutes}.");
        if (timer.Rounds is < 1 or > MaxRounds) result.Errors.Add($"{at}.timer.rounds must be 1 … {MaxRounds}.");
        if (timer.Blink != null && action == DeckActionType.TimerStopwatch) result.Errors.Add($"{at}.timer.blink: a stopwatch never runs out.");
    }

    /// <summary>The rules to save; an empty list takes them off.</summary>
    private static List<KeyLookRule>? RulesOf(List<LookRuleChange> rules) => rules.Count == 0 ? null : rules.Select(r => r.ToRule()).ToList();
}
