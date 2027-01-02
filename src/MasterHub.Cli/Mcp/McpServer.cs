using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;

namespace MasterHub.Cli.Mcp;

/// <summary>
/// <c>masterhub-cli --mcp</c> (T-26): a Model Context Protocol server over stdio (JSON-RPC 2.0, one message per line) that lets an AI
/// assistant design the deck. It only bridges to the running app's local API – it never touches the deck or the profile files – and it
/// <b>re-reads the port and token on every call</b>, so an app that restarted is found again. Every request it makes says it comes from an
/// assistant, so the app applies the assistant's limits (see <see cref="AssistantGuard"/>); the server cannot lift them, and there is no tool
/// that reaches the hardware directly.
/// </summary>
public sealed partial class McpServer
{
    /// <summary>Protocol versions it speaks, newest first. A client that asks for one of them gets it echoed.</summary>
    public static readonly string[] SupportedVersions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

    public const string DesignGuideUri = "masterhub://design-guide";

    private readonly Func<ILocalApiClient> _connect;
    private readonly bool _deckOnly;

    /// <param name="connect">Opens a connection to the app (reads port and token). Called for every tool call.</param>
    /// <param name="deckOnly"><c>--mcp-deck</c>: only the tools that talk to the person at the deck, none that change the configuration.</param>
    public McpServer(Func<ILocalApiClient> connect, bool deckOnly = false)
    {
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _deckOnly = deckOnly;
    }

    /// <summary>Reads one message per line until the input ends.</summary>
    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        string? line;
        while (!ct.IsCancellationRequested && (line = await input.ReadLineAsync(ct)) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            string? answer = await HandleAsync(line, ct);
            if (answer == null) continue;   // a notification: no answer
            await output.WriteLineAsync(answer);
            await output.FlushAsync(ct);
        }
    }

    /// <summary>Handles one message. Returns the JSON answer, or <c>null</c> for a notification.</summary>
    public async Task<string?> HandleAsync(string message, CancellationToken ct = default)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(message); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }

        if (root is not JsonObject request) return Error(null, -32600, "Invalid request: a JSON object is expected");

        var id = request["id"]?.DeepClone();
        string? method = request["method"]?.GetValue<string>();
        if (method == null) return id == null ? null : Error(id, -32600, "Invalid request: no method");

        bool isNotification = id == null;
        var args = request["params"] as JsonObject;

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(args),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = Tools(_deckOnly) },
                "tools/call" => await CallAsync(args, ct),
                "resources/list" => new JsonObject
                {
                    ["resources"] = new JsonArray(new JsonObject
                    {
                        ["uri"] = DesignGuideUri,
                        ["name"] = "MasterHub design guide",
                        ["description"] = "Hardware facts and rules for designing keys, lights and profiles.",
                        ["mimeType"] = "text/markdown"
                    })
                },
                "resources/read" => ReadResource(args),
                "prompts/list" => new JsonObject { ["prompts"] = new JsonArray() },
                _ when method.StartsWith("notifications/", StringComparison.Ordinal) => null,
                _ => throw new McpException(-32601, $"Method not found: {method}")
            };

            if (isNotification) return null;
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result ?? new JsonObject() }.ToJsonString();
        }
        catch (McpException ex)
        {
            return isNotification ? null : Error(id, ex.Code, ex.Message);
        }
    }

    // ── protocol ────────────────────────────────────────────────────────────────────────────

    private static JsonObject Initialize(JsonObject? args)
    {
        string? asked = args?["protocolVersion"]?.GetValue<string>();
        string version = asked != null && SupportedVersions.Contains(asked) ? asked : SupportedVersions[0];

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["resources"] = new JsonObject() },
            ["serverInfo"] = new JsonObject { ["name"] = "masterhub", ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
            ["instructions"] = "Read the resource masterhub://design-guide (or call design_guide) before designing keys. The MasterHub app must be running."
        };
    }

    private static JsonObject ReadResource(JsonObject? args)
    {
        string? uri = args?["uri"]?.GetValue<string>();
        if (uri != DesignGuideUri) throw new McpException(-32002, $"Resource not found: {uri}");

        return new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["uri"] = DesignGuideUri, ["mimeType"] = "text/markdown", ["text"] = DesignGuide.Text })
        };
    }

    private static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();

    private sealed class McpException : Exception
    {
        public McpException(int code, string message) : base(message) => Code = code;
        public int Code { get; }
    }

    // ── tools ───────────────────────────────────────────────────────────────────────────────

    private static JsonObject Schema(string description, JsonObject properties, params string[] required) => new()
    {
        ["description"] = description,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray())
        }
    };

    private static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

    private static JsonArray Tools(bool deckOnly)
    {
        static JsonObject Profile() => Str("Profile name or id. Leave out for the profile that is on the deck now.");   // a node can have one parent only: a new one each time
        var tools = new (string Name, JsonObject Def)[]
        {
            ("design_guide", Schema("The hardware facts and rules for designing the deck. Read this first.", new JsonObject())),
            ("list_modules", Schema("Which modules are connected (keys, faders, rollers, knobs, dial, base).", new JsonObject())),
            ("list_actions", Schema("The actions a key can run, with the limits an assistant has for each.",
                new JsonObject { ["search"] = Str("Only names that contain this text.") })),
            ("list_profiles", Schema("The profiles and which one is on the deck.", new JsonObject())),
            ("get_profile", Schema("One profile as JSON (credentials removed).", new JsonObject { ["profile"] = Profile() })),
            ("activate_profile", Schema("Put a profile on the deck.", new JsonObject { ["profile"] = Str("Profile name or id.") }, "profile")),
            ("preview_key", Schema("Look at a key before saving it: returns the picture the deck would show (72x72), without changing anything. Takes the same fields as set_control, so a refused design is refused here too.",
                new JsonObject
                {
                    ["control"] = Str("keys.0 … keys.14; leave out to preview as keys.0."),
                    ["action"] = Str("A DeckActionType name from list_actions."),
                    ["parameter"] = Str("The action parameter, as in set_control."),
                    ["title"] = Str("Label, up to 12 characters fit the LCD."),
                    ["subtitle"] = Str("Second line."),
                    ["background"] = Str("#rrggbb"),
                    ["text_color"] = Str("#rrggbb"),
                    ["image"] = Str("A picture from add_image or add_animation (or 'none' to take it off). Give title and subtitle \"\" to show the picture alone."),
                    ["icon"] = IconSchema(),
                    ["icon_color"] = IconColorSchema(),
                    ["live_value"] = LiveValueSchema(),
                    ["style"] = StyleSchema()
                })),
            ("set_control", Schema("Change one control: a key, a fader, a roller, a knob or the dial. A change without 'action' only changes how it looks and keeps what it does. All or nothing: a refused change says why.",
                new JsonObject
                {
                    ["control"] = Str("keys.0 … keys.14 (0 = top left), optionally ':hold' or ':double'; faders.0 … faders.4; rollers.0, rollers.1; knobs.0 … knobs.2 and dial (their click: ':press', ':hold', ':double')."),
                    ["action"] = Str("Keys and clicks: a DeckActionType name from list_actions. Faders: a target. Roller, knob and dial turns: a turn job. See design_guide."),
                    ["parameter"] = Str("The action's parameter (a hotkey like 'Ctrl+Shift+M', a URL, a path, a process name)."),
                    ["title"] = Str("Label, up to 12 characters fit the LCD."),
                    ["subtitle"] = Str("Second line."),
                    ["background"] = Str("#rrggbb"),
                    ["text_color"] = Str("#rrggbb"),
                    ["image"] = Str("A picture from add_image or add_animation (or 'none' to take it off). Give title and subtitle \"\" to show the picture alone."),
                    ["icon"] = IconSchema(),
                    ["icon_color"] = IconColorSchema(),
                    ["style"] = StyleSchema(),
                    ["color"] = Str("#rrggbb light of a fader, knob or the dial."),
                    ["brightness"] = new JsonObject { ["type"] = "integer", ["description"] = "0–100, fader, knob or dial (dial from 1)." },
                    ["face"] = FaceSchema(),
                    ["live_value"] = LiveValueSchema(),
                    ["more_faces"] = MoreFacesSchema(),
                    ["show_timers"] = ShowTimersSchema(),
                    ["rules"] = RulesSchema(),
                    ["timer"] = TimerSchema(),
                    ["page"] = new JsonObject { ["type"] = "integer", ["description"] = "Page of the profile, from 1." },
                    ["profile"] = Profile()
                }, "control")),
            ("clear_control", Schema("Empty a control (a key, a fader, a turn job or one click binding).",
                new JsonObject
                {
                    ["control"] = Str("The control id, as in set_control."),
                    ["page"] = new JsonObject { ["type"] = "integer", ["description"] = "Page of the profile, from 1." },
                    ["profile"] = Profile()
                }, "control")),
            ("set_lights", Schema("Set the deck's lights for now (not saved; they stay until another profile is applied).",
                new JsonObject { ["mode"] = Str("profile, off, color or rainbow."), ["color"] = Str("#rrggbb, only with mode 'color'.") }, "mode")),
            SceneTool(),
            IconTool()
        };

        var all = tools.Concat(DesignTools()).Concat(DialTools());
        if (deckOnly) all = all.Where(t => t.Name == "list_modules" || DialTools().Any(d => d.Name == t.Name));

        return new JsonArray(all.Select(t =>
        {
            t.Def["name"] = t.Name;
            return (JsonNode)t.Def;
        }).ToArray());
    }

    private async Task<JsonObject> CallAsync(JsonObject? args, CancellationToken ct)
    {
        string name = args?["name"]?.GetValue<string>() ?? throw new McpException(-32602, "Invalid params: no tool name");
        var arguments = args["arguments"] as JsonObject ?? new JsonObject();

        if (!Tools(_deckOnly).Any(t => t!["name"]!.GetValue<string>() == name)) throw new McpException(-32602, $"Unknown tool: {name}");

        try
        {
            if (name == "preview_key") return await PreviewKeyAsync(arguments, ct);

            string text = name switch
            {
                "design_guide" => DesignGuide.Text,
                "read_controls" or "notify" or "show_status" or "ask_physical" => await CallDialToolAsync(name, arguments, ct),
                "list_icons" => ListIcons(Text(arguments, "search")),
                "list_actions" => ListActions(Text(arguments, "search")),
                _ => await CallApiToolAsync(name, arguments, ct)
            };
            return ToolResult(text, isError: false);
        }
        catch (MasterHubNotRunningException ex)
        {
            return ToolResult(ex.Message + " Ask the user to start MasterHub, then try again.", isError: true);
        }
        catch (ApiException ex)
        {
            var lines = new List<string> { ex.Message };
            lines.AddRange(ex.Errors.Select(e => "- " + e));
            if (ex.Warnings.Count > 0) lines.AddRange(ex.Warnings.Select(w => "warning: " + w));
            return ToolResult(string.Join('\n', lines), isError: true);
        }
        catch (ToolInputException ex)
        {
            return ToolResult(ex.Message, isError: true);
        }
    }

    private async Task<string> CallApiToolAsync(string name, JsonObject a, CancellationToken ct)
    {
        using var client = _connect();   // port and token are read again for every call

        switch (name)
        {
            case "create_profile" or "add_page" or "delete_page" or "list_apps" or "add_image" or "add_animation":
                return await CallDesignToolAsync(client, name, a, ct);

            case "list_modules":
                return Json(await client.GetModulesAsync(ct));

            case "list_profiles":
            {
                var state = await client.GetStateAsync(ct);
                return Json(new
                {
                    active = state.ActiveProfileId,
                    profiles = state.Profiles.Select(p => new { id = p.Id, name = p.Name, isHome = p.IsDefault })
                });
            }

            case "get_profile":
                return (await client.GetProfileAsync((await ResolveAsync(client, Text(a, "profile"), ct)).Id, ct)).GetRawText();

            case "activate_profile":
            {
                var target = await ResolveAsync(client, Text(a, "profile"), ct, required: true);
                await client.ActivateProfileAsync(target.Id, ct);
                return $"\"{target.Name}\" is on the deck now.";
            }

            case "set_control":
            case "clear_control":
            {
                var target = await ResolveAsync(client, Text(a, "profile"), ct);
                bool clear = name == "clear_control";
                var change = new ControlChange
                {
                    Control = Text(a, "control") ?? "",
                    Clear = clear,
                    Action = clear ? null : Text(a, "action"),
                    Parameter = clear ? null : Text(a, "parameter"),
                    Title = clear ? null : Text(a, "title"),
                    Subtitle = clear ? null : Text(a, "subtitle"),
                    BackgroundColorHex = clear ? null : Text(a, "background"),
                    TextColorHex = clear ? null : Text(a, "text_color"),
                    Image = clear ? null : Text(a, "image"),
                    Icon = clear ? null : Text(a, "icon"),
                    IconColor = clear ? null : Text(a, "icon_color"),
                    Style = clear ? null : Style(a),
                    Color = clear ? null : Text(a, "color"),
                    Brightness = !clear && a["brightness"] is JsonValue b && b.TryGetValue<int>(out int level) ? level : null,
                    Face = clear ? null : Face(a),
                    LiveValue = clear ? null : LiveValue(a),
                    MoreFaces = clear ? null : MoreFaces(a),
                    ShowTimers = clear ? null : ShowTimers(a),
                    Rules = clear ? null : Rules(a),
                    Timer = clear ? null : Timer(a),
                    Page = a["page"] is JsonValue v && v.TryGetValue<int>(out int page) ? page : null
                };

                var result = await client.SetControlsAsync(target.Id, new[] { change }, ct);
                string warnings = result.Warnings is { Count: > 0 } ? " Warnings: " + string.Join(" ", result.Warnings) : "";
                return $"Changed {change.Control} in \"{target.Name}\"." + warnings;
            }

            case "set_scene":
                return await SetSceneAsync(client, a, ct);

            case "set_lights":
                await client.SetLightsAsync(Text(a, "mode") ?? "", Text(a, "color"), ct);
                return "The lights are set.";

            default:
                throw new McpException(-32602, $"Unknown tool: {name}");
        }
    }

    /// <summary>The picture of a key as an MCP <c>image</c> block (so the model can look at it) plus a line of text; nothing is changed.</summary>
    private async Task<JsonObject> PreviewKeyAsync(JsonObject a, CancellationToken ct)
    {
        using var client = _connect();
        var change = new ControlChange
        {
            Control = Text(a, "control") ?? "keys.0",
            Action = Text(a, "action"),
            Parameter = Text(a, "parameter"),
            Title = Text(a, "title"),
            Subtitle = Text(a, "subtitle"),
            BackgroundColorHex = Text(a, "background"),
            TextColorHex = Text(a, "text_color"),
            Image = Text(a, "image"),
            Icon = Text(a, "icon"),
            IconColor = Text(a, "icon_color"),
            LiveValue = LiveValue(a),
            Style = Style(a)
        };

        var preview = await client.PreviewKeyAsync(change, ct);
        string warnings = preview.Warnings is { Count: > 0 } ? " Warnings: " + string.Join(" ", preview.Warnings) : "";
        return new JsonObject
        {
            ["content"] = new JsonArray(
                new JsonObject { ["type"] = "image", ["data"] = preview.Data, ["mimeType"] = "image/png" },
                new JsonObject { ["type"] = "text", ["text"] = $"{change.Control} as the deck would show it ({preview.Width}x{preview.Height}). Nothing was saved." + warnings }),
            ["isError"] = false
        };
    }

    private static async Task<ApiProfile> ResolveAsync(ILocalApiClient client, string? query, CancellationToken ct, bool required = false)
    {
        var state = await client.GetStateAsync(ct);
        if (string.IsNullOrWhiteSpace(query))
        {
            if (required) throw new ToolInputException("Say which profile: its name or its id.");
            query = state.ActiveProfileId;
        }

        return ProfileResolver.Resolve(state.Profiles, query, out string? problem) ?? throw new ToolInputException(problem ?? "Unknown profile.");
    }

    private static string ListActions(string? search)
    {
        var holdOnly = new[] { DeckActionType.SystemShutdown, DeckActionType.SystemRestart, DeckActionType.SystemSleep, DeckActionType.CloseApplication, DeckActionType.SystemVirtualDesktopClose };

        var actions = Enum.GetValues<DeckActionType>()
            .Where(x => x is not (DeckActionType.None or DeckActionType.DefaultNumber or DeckActionType.StreamDeckPluginAction))
            .Select(x => x.ToString())
            .Where(n => string.IsNullOrWhiteSpace(search) || n.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new
            {
                name = n,
                limit = n == nameof(DeckActionType.HomeAssistantCallService) ? "not allowed for an assistant"
                    : holdOnly.Any(h => h.ToString() == n) ? "only on a hold (keys.N:hold)"
                    : n == nameof(DeckActionType.Hotkey) ? "closing shortcuts (Alt+F4, Ctrl+W …) only on a hold"
                    : n is nameof(DeckActionType.OpenApplication) or nameof(DeckActionType.OpenFile) ? "no scripts, installers or shells"
                    : null
            });

        return Json(actions);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────

    private sealed class ToolInputException : Exception
    {
        public ToolInputException(string message) : base(message) { }
    }

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out string? s) ? s : null;

    private static string Json(object value) => JsonSerializer.Serialize(value, ApiJson.Options);

    private static JsonObject ToolResult(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError
    };
}
