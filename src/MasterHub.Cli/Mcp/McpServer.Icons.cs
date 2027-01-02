using System.Linq;
using System.Text.Json.Nodes;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.Cli.Mcp;

/// <summary><c>list_icons</c>: finds icons of the bundled library (T-21). The library is part of this program, so the app is not asked.</summary>
public sealed partial class McpServer
{
    private const int MaxListedIcons = 60;

    private static JsonObject IconSchema() =>
        Str("An icon as the key's picture: 'lucide:<name>' from list_icons, 'emoji:<one emoji>', or 'none' to take it off. Not together with 'image'.");

    private static JsonObject IconColorSchema() => Str("#rrggbb of the icon. Without it the icon takes the colour of the key's text; an emoji keeps its own colours.");

    private static (string Name, JsonObject Def) IconTool() =>
        ("list_icons", Schema($"Find an icon for a key by English words (the best match first, {MaxListedIcons} at most). Give the answer as 'icon' to preview_key or set_control.",
            new JsonObject { ["search"] = Str("What it shows, for example 'music', 'arrow up', 'microphone off'.") }, "search"));

    private static string ListIcons(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) throw new ToolInputException("Say what the icon shows, for example 'music'.");
        var found = IconLibrary.Shared.Search(search, MaxListedIcons);
        return found.Count == 0
            ? $"No icon matches \"{search}\". Try one simpler English word."
            : string.Join('\n', found.Select(i => IconRef.LucidePrefix + i.Name));
    }
}
