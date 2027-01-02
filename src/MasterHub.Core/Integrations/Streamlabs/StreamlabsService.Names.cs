using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Streamlabs;

/// <summary>The names Streamlabs knows, for the lists in the inspector.</summary>
public sealed partial class StreamlabsService
{
    public async Task<IReadOnlyList<string>?> GetAudioSourceNamesAsync(CancellationToken cancellationToken = default) =>
        await NamesAsync(await ReadAsync("AudioService", "getSources", cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<(string Source, string Scene)>?> GetSceneSourcesAsync(CancellationToken cancellationToken = default)
    {
        var scenes = await ReadAsync("ScenesService", "getScenes", cancellationToken).ConfigureAwait(false);
        if (scenes is not { ValueKind: JsonValueKind.Array } list) return null;

        var found = new List<(string, string)>();
        foreach (var scene in list.EnumerateArray())
        {
            string? id = Text(scene, "id"), name = Text(scene, "name");
            if (id == null || name == null) continue;

            string resource = Text(scene, "resourceId") ?? $"Scene[{JsonSerializer.Serialize(id)}]";
            var items = await ReadAsync(resource, "getItems", cancellationToken).ConfigureAwait(false);
            foreach (string source in await NamesAsync(items, cancellationToken).ConfigureAwait(false) ?? []) found.Add((source, name));
        }
        return found;
    }

    private async Task<List<string>?> NamesAsync(JsonElement? list, CancellationToken cancellationToken)
    {
        if (list is not { ValueKind: JsonValueKind.Array } array) return null;

        var names = new List<string>();
        foreach (var entry in array.EnumerateArray())
        {
            string? name = Text(entry, "name");
            if (name == null && Text(entry, "resourceId") is { } resource)   // a reference without its fields
                name = Text(await ReadAsync(resource, "getModel", cancellationToken).ConfigureAwait(false), "name");
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
        }
        return names;
    }
}
