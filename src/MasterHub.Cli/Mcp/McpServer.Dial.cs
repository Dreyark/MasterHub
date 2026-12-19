using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;

namespace MasterHub.Cli.Mcp;

/// <summary>The tools that talk to the person at the deck (T-19): a message, a status, a question answered on the keys.</summary>
public sealed partial class McpServer
{
    /// <summary>The longest a question may wait: the server answers nothing else while it waits.</summary>
    private const int MaxAskSeconds = 300;

    private static (string Name, JsonObject Def)[] DialTools() => new (string, JsonObject)[]
    {
        ("read_controls", Schema("Where the deck's faders are (0–100, left to right) and which keys are held right now (1 = top left). Knobs and the dial are endless, so they have no position.",
            new JsonObject())),
        ("notify", Schema("Show a short message on the dial (without a dial: across all the keys) for a few seconds; the base's edge breathes in the colour.",
            new JsonObject
            {
                ["text"] = Str("Up to 120 characters; short is readable."),
                ["title"] = Str("Up to 24 characters."),
                ["color"] = Str("#rrggbb"),
                ["seconds"] = new JsonObject { ["type"] = "integer", ["description"] = "1–60, default 5." }
            }, "text")),
        ("show_status", Schema("Keep a message on the dial (without a dial: on the top row of keys, until a press there) until it is cleared (e.g. what you are working on).",
            new JsonObject
            {
                ["text"] = Str("Up to 120 characters."),
                ["title"] = Str("Up to 24 characters."),
                ["color"] = Str("#rrggbb"),
                ["clear"] = new JsonObject { ["type"] = "boolean", ["description"] = "true takes the status off the dial." }
            })),
        ("ask_physical", Schema("Ask the person at the deck: the question is on the dial (without a dial: on the keys above the answers), the answers are on the keys. Waits and returns the answer. While it waits the keys answer instead of doing their job; a press of the dial dismisses it.",
            new JsonObject
            {
                ["question"] = Str("Up to 120 characters."),
                ["answers"] = new JsonObject { ["type"] = "array", ["items"] = Str("Up to 14 characters."), ["description"] = "1–5 answers." },
                ["color"] = Str("#rrggbb"),
                ["timeout_seconds"] = new JsonObject { ["type"] = "integer", ["description"] = "5–300, default 60." }
            }, "question", "answers"))
    };

    private async Task<string> CallDialToolAsync(string name, JsonObject a, CancellationToken ct)
    {
        using var client = _connect();
        if (name == "read_controls") return await ReadControlsAsync(client, ct);

        var message = new DialMessageRequest { Text = Text(a, "text"), Title = Text(a, "title"), Color = Text(a, "color") };

        if (name == "notify")
        {
            message.Seconds = Number(a, "seconds");
            await client.NotifyAsync(message, ct);
            return "The message is on the deck.";
        }

        if (name == "show_status")
        {
            message.Clear = a["clear"] is JsonValue c && c.TryGetValue<bool>(out bool clear) && clear;
            await client.SetDialStatusAsync(message, ct);
            return message.Clear ? "The status is off the deck." : "The status is on the deck.";
        }

        var answers = (a["answers"] as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToList() ?? new List<string>();
        var result = await client.AskAsync(new AskRequest
        {
            Question = Text(a, "question"),
            Answers = answers,
            Color = Text(a, "color"),
            TimeoutSeconds = Math.Min(Number(a, "timeout_seconds") ?? 60, MaxAskSeconds)
        }, ct);

        while (result.State == "pending")
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);
            result = await client.GetAskAsync(result.Id, ct);
        }

        return result.State switch
        {
            "answered" => "Answer: " + result.Answer,
            "dismissed" => "The person dismissed the question without answering.",
            _ => "Nobody answered in time."
        };
    }

    private static async Task<string> ReadControlsAsync(ILocalApiClient client, CancellationToken ct)
    {
        var modules = await client.GetModulesAsync(ct);
        var controls = await client.GetControlsAsync(ct);
        return Json(new
        {
            faders = modules.Faders ? controls.Faders : null,   // null: no fader module, not five faders at zero
            keysHeld = modules.Keys ? controls.KeysPressed.Select((down, i) => (down, i)).Where(k => k.down).Select(k => k.i + 1).ToList() : null,
            standby = controls.Standby
        });
    }

    private static int? Number(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<int>(out int n) ? n : null;
}
