using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using MasterHub.Core.Api;

namespace MasterHub.Cli.Mcp;

/// <summary>The <c>rules</c> and <c>timer</c> arguments of set_control: "When" rules (T-12) and the settings of a timer key (T-13).</summary>
public sealed partial class McpServer
{
    private static JsonObject RulesSchema() => new()
    {
        ["type"] = "array",
        ["description"] = "keys.N, knobs.N or dial: how it looks while something holds. Rules lie on top of each other, a later one wins. Up to 8; replaces the ones before, [] removes them. A knob and the dial only take 'background'.",
        ["items"] = new JsonObject { ["type"] = "object", ["properties"] = RuleFields() }
    };

    private static JsonObject RuleFields() => new()
    {
        ["when"] = Choice("cpu, ram, gpu, cpu_temp and gpu_temp need 'above'; app_in_front needs 'app'; time_between needs 'time'; status_* is what an app or Claude Code reports.",
            "cpu_above", "ram_above", "gpu_above", "cpu_temp_above", "gpu_temp_above", "music_playing", "mic_muted", "master_muted", "app_in_front", "time_between",
            "status_waiting", "status_working", "status_done", "status_error"),
        ["above"] = Amount("number", "Percent or °C."),
        ["app"] = Str("Program name, e.g. obs64."),
        ["time"] = Str("HH:MM-HH:MM, may run over midnight."),
        ["background"] = Str("#rrggbb"),
        ["text_color"] = Str("#rrggbb"),
        ["title"] = Str("Label while it holds."),
        ["subtitle"] = Str("Second line while it holds.")
    };

    private static List<LookRuleChange>? Rules(JsonObject arguments) => arguments["rules"] switch
    {
        null => null,
        JsonArray list when list.All(r => r is JsonObject) => list.Select(r => Rule(r!.AsObject())).ToList(),
        _ => throw new ToolInputException("'rules' is a list of objects, for example [{\"when\":\"mic_muted\",\"background\":\"#B3261E\"}].")
    };

    private static LookRuleChange Rule(JsonObject given)
    {
        RefuseUnknown(given, RuleFields(), "rules");
        return new LookRuleChange
        {
            When = given["when"]?.ToString().Replace("_", ""),
            Above = Real(given, "above", "rules"),
            App = given["app"]?.ToString(),
            Time = given["time"]?.ToString(),
            BackgroundColorHex = given["background"]?.ToString(),
            TextColorHex = given["text_color"]?.ToString(),
            Title = given["title"]?.ToString(),
            Subtitle = given["subtitle"]?.ToString()
        };
    }

    private static JsonObject TimerSchema() => new()
    {
        ["type"] = "object",
        ["description"] = "keys.N with the action TimerCountdown, TimerPomodoro or TimerStopwatch. What is left out stays as it is.",
        ["properties"] = TimerFields()
    };

    private static JsonObject TimerFields() => new()
    {
        ["seconds"] = Amount("integer", "Countdown: its length."),
        ["work_minutes"] = Amount("integer", "Pomodoro, default 25."),
        ["break_minutes"] = Amount("integer", "Pomodoro, default 5."),
        ["long_break_minutes"] = Amount("integer", "Pomodoro, default 15."),
        ["rounds"] = Amount("integer", "Pomodoro: work phases before a long break, default 4."),
        ["auto_start"] = Amount("boolean", "Pomodoro: the next phase starts without a press."),
        ["blink"] = Amount("boolean", "Blink red when the time is up (default on)."),
        ["ring"] = Amount("boolean", "A line around the key shows the time left."),
        ["clock"] = Amount("boolean", "A clock face in place of the title.")
    };

    private static TimerChange? Timer(JsonObject arguments)
    {
        if (arguments["timer"] is not { } node) return null;
        if (node is not JsonObject given) throw new ToolInputException("'timer' is an object, for example {\"seconds\":600,\"ring\":true}.");

        RefuseUnknown(given, TimerFields(), "timer");
        return new TimerChange
        {
            Seconds = Whole(given, "seconds", "timer"),
            WorkMinutes = Whole(given, "work_minutes", "timer"),
            BreakMinutes = Whole(given, "break_minutes", "timer"),
            LongBreakMinutes = Whole(given, "long_break_minutes", "timer"),
            Rounds = Whole(given, "rounds", "timer"),
            AutoStart = Truth(given, "auto_start", "timer"),
            Blink = Truth(given, "blink", "timer"),
            Ring = Truth(given, "ring", "timer"),
            Clock = Truth(given, "clock", "timer")
        };
    }

    /// <summary>A misspelt field would otherwise be dropped without a word.</summary>
    private static void RefuseUnknown(JsonObject given, JsonObject fields, string of)
    {
        var known = fields.Select(p => p.Key).ToList();
        if (given.Select(p => p.Key).FirstOrDefault(k => !known.Contains(k)) is { } unknown)
            throw new ToolInputException($"{of}.{unknown} is not known ({string.Join(", ", known)}).");
    }

    private static bool? Truth(JsonObject given, string name, string of) => given[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out bool on) => on,
        _ => throw new ToolInputException($"{of}.{name} is true or false.")
    };
}
