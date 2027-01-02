using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using MasterHub.Core.Api;

namespace MasterHub.Cli.Mcp;

/// <summary>The <c>face</c>, <c>live_value</c> and <c>show_timers</c> arguments of set_control: what the screen of the dial shows (T-11).</summary>
public sealed partial class McpServer
{
    private static JsonObject FaceSchema() => Choice("dial only: what its screen shows. 'image' is its picture or colour; 'live_value' needs live_value.", "image", "clock", "live_value");

    private static JsonObject ShowTimersSchema() => new() { ["type"] = "boolean", ["description"] = "dial only: show the time left while a timer runs." };

    private static JsonObject LiveValueSchema() => new()
    {
        ["type"] = "object",
        ["description"] = "A value that keeps itself up to date: on a key (keys.N, without 'action'; the title says what it is) or on the screen of the dial, with a ring. Replaces the one before as a whole.",
        ["properties"] = new JsonObject
        {
            ["source"] = Choice("weather needs city, home_assistant needs entity_id, obs needs obs_stat, computer needs pc_stat, web_address and calendar_next need url and \"more power\".",
                "weather", "home_assistant", "mouse_battery", "twitch_viewers", "kick_viewers", "youtube_viewers", "obs", "computer", "web_address", "calendar_next"),
            ["city"] = Str("e.g. Gdynia"),
            ["entity_id"] = Str("e.g. sensor.living_room_temperature"),
            ["channel"] = Str("For the viewers sources: the name of a channel; left out = the user's own (on YouTube the one in the settings). YouTube: @name."),
            ["obs_stat"] = Choice("For obs; the value comes with its unit. Limits: percent, kb/s, minutes, GB. 'dropped_frames' and 'bitrate' are of the running stream.",
                "dropped_frames", "bitrate", "stream_time", "record_time", "fps", "cpu", "free_space"),
            ["pc_stat"] = Choice("For computer; the value comes with its unit: percent, degrees Celsius, GB, Mb/s (network) or MB/s (disks). 'fps' is of the game in front and, like cpu_temperature, shows a dash when this PC does not measure it.",
                "cpu_load", "cpu_temperature", "gpu_load", "gpu_temperature", "memory_load", "memory_used", "download", "upload", "disk_read", "disk_write", "drive_used", "drive_free", "fps"),
            ["drive"] = Str("For drive_used and drive_free, e.g. D:; left out = the drive Windows is on."),
            ["url"] = Str("http(s) address of a text or JSON answer, or of an ICS calendar."),
            ["json_path"] = Str("Where the value is in the JSON, e.g. data.items.0.price."),
            ["refresh_seconds"] = Amount("integer", "5–86400, default 60 (obs: 5; computer: 1 or more, default 2; its drives 10 or more, default 60)."),
            ["before"] = Str("Text before the value, up to 16 characters."),
            ["after"] = Str("Text after the value, e.g. a unit."),
            ["decimals"] = Amount("integer", "0–4; left out = as it came."),
            ["caption"] = Str("dial only: what the value is, up to 24 characters."),
            ["maximum"] = Amount("number", "The value at which the ring of the dial is full."),
            ["warn_at"] = Amount("number", "From here the value is yellow."),
            ["alert_at"] = Amount("number", "From here the value is red."),
            ["worse"] = Choice("Which side of the limits is the bad one (default higher).", "higher", "lower")
        }
    };

    private static JsonObject MoreFacesSchema() => new()
    {
        ["type"] = "array",
        ["description"] = "dial only: up to 5 screens behind the first one; the turn job DialFaces goes through them. Replaces the ones before; [] removes them.",
        ["items"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["face"] = FaceSchema(), ["live_value"] = LiveValueSchema() } }
    };

    private static List<DialFaceChange>? MoreFaces(JsonObject arguments) => arguments["more_faces"] switch
    {
        null => null,
        JsonArray list when list.All(f => f is JsonObject) => list.Select(f => new DialFaceChange { Face = Face(f!.AsObject()), LiveValue = LiveValue(f.AsObject()) }).ToList(),
        _ => throw new ToolInputException("'more_faces' is a list of objects, for example [{\"face\":\"clock\"}].")
    };

    private static JsonObject Amount(string type, string description) => new() { ["type"] = type, ["description"] = description };

    private static string? Face(JsonObject arguments) => Text(arguments, "face")?.Replace("_", "");

    private static bool? ShowTimers(JsonObject arguments) => arguments["show_timers"] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out bool on) => on,
        _ => throw new ToolInputException("'show_timers' is true or false.")
    };

    private static LiveValueChange? LiveValue(JsonObject arguments)
    {
        if (arguments["live_value"] is not { } node) return null;
        if (node is not JsonObject given) throw new ToolInputException("'live_value' is an object, for example {\"source\":\"weather\",\"city\":\"Gdynia\"}.");

        RefuseUnknown(given, LiveValueSchema()["properties"]!.AsObject(), "live_value");

        return new LiveValueChange
        {
            Source = given["source"]?.ToString().Replace("_", ""),
            City = given["city"]?.ToString(),
            EntityId = given["entity_id"]?.ToString(),
            Channel = given["channel"]?.ToString(),
            ObsStat = given["obs_stat"]?.ToString().Replace("_", ""),
            PcStat = given["pc_stat"]?.ToString().Replace("_", ""),
            Drive = given["drive"]?.ToString(),
            Url = given["url"]?.ToString(),
            JsonPath = given["json_path"]?.ToString(),
            RefreshSeconds = Whole(given, "refresh_seconds"),
            Before = given["before"]?.ToString(),
            After = given["after"]?.ToString(),
            Decimals = Whole(given, "decimals"),
            Caption = given["caption"]?.ToString(),
            Maximum = Real(given, "maximum"),
            WarnAt = Real(given, "warn_at"),
            AlertAt = Real(given, "alert_at"),
            Worse = given["worse"]?.ToString()
        };
    }

    private static int? Whole(JsonObject given, string name, string of = "live_value") => given[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<int>(out int number) => number,
        _ => throw new ToolInputException($"{of}.{name} is a whole number.")
    };

    private static double? Real(JsonObject given, string name, string of = "live_value") => given[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<double>(out double number) => number,
        _ => throw new ToolInputException($"{of}.{name} is a number.")
    };
}
