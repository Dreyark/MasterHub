using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Profiles;

namespace MasterHub.Cli.Mcp;

/// <summary><c>set_scene</c>: the living deck behind the keys (T-23).</summary>
public sealed partial class McpServer
{
    private static (string Name, JsonObject Def) SceneTool()
    {
        static JsonObject Whole(string description) => new() { ["type"] = "integer", ["description"] = description };
        static JsonObject Switch(string description) => new() { ["type"] = "boolean", ["description"] = description };
        string limits = $"{DeckSceneModel.MinPercent}-{DeckSceneModel.MaxPercent} percent, normally 100.";

        return ("set_scene", Schema("Put a slowly moving scene behind the keys, change it, or take it off. It is saved in the profile. What you leave out stays as it is; without 'kind' or 'preset' only a scene that is there already is changed.",
            new JsonObject
            {
                ["kind"] = Choice("Which scene.", Enum.GetNames<DeckSceneKind>().Select(n => n.ToLowerInvariant()).ToArray()),
                ["preset"] = Str("A scene the user saved under this name, instead of 'kind'. The other settings change it for this page only."),
                ["clear"] = Switch("Take the scene off; the wallpaper the page had comes back. Give nothing else but page and profile."),
                ["color"] = Str("#rrggbb, or 'none' for the scene's own colour."),
                ["speed"] = Whole("How fast it moves: " + limits),
                ["density"] = Whole("How much there is of it: " + limits),
                ["ripples"] = Switch("A pressed key sends a ring over the deck."),
                ["lights_follow"] = Switch("The edge light, faders and knobs take the scene's colour."),
                ["follows_load"] = Switch("The busier the processor, the faster it moves."),
                ["follows_cover"] = Switch("While music plays, the scene takes the main colour of the album cover."),
                ["page"] = Whole("Page of the profile, from 1. Leave out for every page."),
                ["profile"] = Str("Profile name or id. Leave out for the profile that is on the deck now.")
            }));
    }

    private static async Task<string> SetSceneAsync(ILocalApiClient client, JsonObject a, CancellationToken ct)
    {
        var request = new SceneRequest
        {
            Kind = Text(a, "kind"),
            Preset = Text(a, "preset"),
            Clear = Typed<bool>(a, "clear", "true or false") ?? false,
            Color = Text(a, "color"),
            Speed = Typed<int>(a, "speed", "a whole number"),
            Density = Typed<int>(a, "density", "a whole number"),
            Ripples = Typed<bool>(a, "ripples", "true or false"),
            LightsFollow = Typed<bool>(a, "lights_follow", "true or false"),
            FollowsLoad = Typed<bool>(a, "follows_load", "true or false"),
            FollowsCover = Typed<bool>(a, "follows_cover", "true or false"),
            Page = Typed<int>(a, "page", "a whole number")
        };
        var target = await ResolveAsync(client, Text(a, "profile"), ct);
        var result = await client.SetSceneAsync(target.Id, request, ct);

        if (request.Clear) return result.Pages == 0 ? $"There was no scene in \"{target.Name}\"." : $"The scene is off ({result.Pages} page(s) of \"{target.Name}\").";
        return $"The scene is set on {result.Pages} page(s) of \"{target.Name}\".";
    }

    /// <summary>An optional value; one of the wrong type is said, not dropped.</summary>
    private static T? Typed<T>(JsonObject a, string name, string expected) where T : struct
    {
        if (a[name] is not { } node) return null;
        return node is JsonValue v && v.TryGetValue<T>(out var value) ? value : throw new ToolInputException($"'{name}' is {expected}.");
    }
}
