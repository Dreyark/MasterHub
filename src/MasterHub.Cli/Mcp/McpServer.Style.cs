using System.Linq;
using System.Text.Json.Nodes;
using MasterHub.Core.Api;

namespace MasterHub.Cli.Mcp;

/// <summary>The <c>style</c> argument of set_control and preview_key (T-21).</summary>
public sealed partial class McpServer
{
    private static JsonObject StyleSchema() => new()
    {
        ["type"] = "object",
        ["description"] = "Extras of the key's look. What you leave out stays as it is.",
        ["properties"] = new JsonObject
        {
            ["background"] = Choice("How the key's colour is laid on.", "flat", "gradient", "glass", "outline"),
            ["pattern"] = Choice("A faint pattern over the colour.", "none", "dots", "stripes", "grid", "checks"),
            ["frame"] = Str("#rrggbb ring around the key, or 'none'."),
            ["badge"] = Str("Up to 3 characters in the corner; \"\" takes it off."),
            ["badge_color"] = Str("#rrggbb"),
            ["motion"] = Choice("Slow animation of the key (not shown by preview_key). Four keys a page at most.", "none", "pulse", "shine", "glow"),
            ["effect"] = Choice("Effect on the whole key. The tube of neon takes the colour of the frame, else of the text.", "none", "film", "glitch", "neon"),
            ["mirror"] = new JsonObject { ["type"] = "boolean", ["description"] = "Show the picture left-to-right reversed." }
        }
    };

    private static JsonObject Choice(string description, params string[] values) => new()
    {
        ["type"] = "string",
        ["description"] = description,
        ["enum"] = new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray())
    };

    private static KeyStyleChange? Style(JsonObject arguments)
    {
        if (arguments["style"] is not { } node) return null;
        if (node is not JsonObject given) throw new ToolInputException("'style' is an object, for example {\"background\":\"gradient\",\"badge\":\"2\"}.");

        // a misspelt field would otherwise be dropped without a word
        var known = StyleSchema()["properties"]!.AsObject().Select(p => p.Key).ToList();
        if (given.Select(p => p.Key).FirstOrDefault(k => !known.Contains(k)) is { } unknown)
            throw new ToolInputException($"style.{unknown} is not known ({string.Join(", ", known)}).");

        bool? mirror = null;
        if (given["mirror"] is { } m)
            mirror = m is JsonValue v && v.TryGetValue<bool>(out bool on) ? on : throw new ToolInputException("style.mirror is true or false.");

        return new KeyStyleChange
        {
            Background = given["background"]?.ToString(),
            Pattern = given["pattern"]?.ToString(),
            Frame = given["frame"]?.ToString(),
            Badge = given["badge"]?.ToString(),   // a number is a badge too
            BadgeColor = given["badge_color"]?.ToString(),
            Motion = given["motion"]?.ToString(),
            Effect = given["effect"]?.ToString(),
            Mirror = mirror
        };
    }
}
