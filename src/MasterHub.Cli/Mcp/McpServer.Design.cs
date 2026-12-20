using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;

namespace MasterHub.Cli.Mcp;

/// <summary>Tools that build up a configuration (T-26): profiles, pages, installed programs.</summary>
public sealed partial class McpServer
{
    private const int MaxListedApps = 100;

    private static (string Name, JsonObject Def)[] DesignTools()
    {
        static JsonObject Profile() => Str("Profile name or id. Leave out for the profile that is on the deck now.");
        static JsonObject Number(string description) => new() { ["type"] = "integer", ["description"] = description };

        return new (string, JsonObject)[]
        {
            ("create_profile", Schema("Make a new empty profile. It is not put on the deck (activate_profile does that).",
                new JsonObject { ["name"] = Str("Name of the profile, 40 characters at most.") }, "name")),
            ("add_page", Schema("Add an empty page of 15 keys at the end of a profile; set_control takes its number.",
                new JsonObject { ["profile"] = Profile(), ["name"] = Str("Name of the page.") })),
            ("delete_page", Schema("Remove a page. The first page stays, and a page with keys on it is refused: clear them first.",
                new JsonObject { ["profile"] = Profile(), ["page"] = Number("Page of the profile, from 2.") }, "page")),
            ("add_image", Schema("Make a picture for a key. Returns an id to give as 'image' to preview_key or set_control. Nothing on the deck changes yet.",
                new JsonObject { ["source"] = Str("SVG text (best: square viewBox, no DOCTYPE, no links to files or the web), or a PNG/JPEG in base64.") }, "source")),
            ("add_animation", Schema("Make a looping animation for a key from 2-60 frames. Returns an id to give as 'image' to set_control.",
                new JsonObject
                {
                    ["frames"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "SVG texts (or base64 PNG/JPEG), in order. Drawn on black." },
                    ["fps"] = Number("Frames a second, 1-10 (default 10); 12 seconds at most.")
                }, "frames")),
            ("list_apps", Schema("Programs and games installed on this PC, with what to give as the parameter of OpenApplication.",
                new JsonObject
                {
                    ["search"] = Str("Only names that contain this text."),
                    ["games_only"] = new JsonObject { ["type"] = "boolean" }
                }))
        };
    }

    private static async Task<string> CallDesignToolAsync(ILocalApiClient client, string name, JsonObject a, CancellationToken ct)
    {
        switch (name)
        {
            case "create_profile":
            {
                var created = await client.CreateProfileAsync(Text(a, "name") ?? "", ct);
                return $"Created the profile \"{created.Name}\". It is not on the deck yet.";
            }

            case "add_page":
            {
                var target = await ResolveAsync(client, Text(a, "profile"), ct);
                var page = await client.AddPageAsync(target.Id, Text(a, "name"), ct);
                return $"\"{target.Name}\" has a new page {page.Page}.";
            }

            case "delete_page":
            {
                var target = await ResolveAsync(client, Text(a, "profile"), ct);
                if (a["page"] is not JsonValue v || !v.TryGetValue<int>(out int number)) throw new ToolInputException("Say which page: its number, from 2.");
                var result = await client.DeletePageAsync(target.Id, number, ct);
                return $"Removed page {result.Page} of \"{target.Name}\"; it has {result.Pages} now. A backup was taken first.";
            }

            case "add_image":
                return $"Added. Use image \"{(await client.AddImageAsync(new ImageRequest { Source = Text(a, "source") ?? "" }, ct)).Image}\".";

            case "add_animation":
            {
                var frames = (a["frames"] as JsonArray)?.Select(f => f is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToList()
                    ?? throw new ToolInputException("Give 'frames': a list of pictures.");
                var request = new ImageRequest { Frames = frames, Fps = a["fps"] is JsonValue r && r.TryGetValue<int>(out int fps) ? fps : null };
                return $"Added. Use image \"{(await client.AddImageAsync(request, ct)).Image}\".";
            }

            default:   // list_apps
            {
                var all = (await client.GetAppsAsync(ct)).Apps;
                string? search = Text(a, "search")?.Trim();
                bool games = a["games_only"] is JsonValue g && g.TryGetValue<bool>(out bool only) && only;
                var found = all.Where(x => (!games || x.IsGame) &&
                                           (string.IsNullOrEmpty(search) || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();
                string more = found.Count > MaxListedApps ? $"\n{found.Count - MaxListedApps} more: narrow it with 'search'." : "";
                return Json(found.Take(MaxListedApps)) + more;
            }
        }
    }
}
