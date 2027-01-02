using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Obs;

/// <summary>The names OBS knows, for the lists in the inspector. <c>null</c> when it did not answer.</summary>
public static class ObsNames
{
    /// <summary>Questions on the way at the same time; a big scene collection has hundreds of sources.</summary>
    private const int AtOnce = 16;

    public static async Task<IReadOnlyList<string>?> GetSceneNamesAsync(this IObsService obs, CancellationToken ct = default)
        => Names(await obs.SendRequestAsync("GetSceneList", null, ct), "scenes", "sceneName");

    public static async Task<IReadOnlyList<string>?> GetSceneCollectionNamesAsync(this IObsService obs, CancellationToken ct = default)
        => Names(await obs.SendRequestAsync("GetSceneCollectionList", null, ct), "sceneCollections");

    public static async Task<IReadOnlyList<string>?> GetProfileNamesAsync(this IObsService obs, CancellationToken ct = default)
        => Names(await obs.SendRequestAsync("GetProfileList", null, ct), "profiles");

    /// <summary>The sources with sound. OBS lists pictures and texts too, but refuses to say whether they are muted.</summary>
    public static async Task<IReadOnlyList<string>?> GetAudioInputNamesAsync(this IObsService obs, CancellationToken ct = default)
    {
        if (Names(await obs.SendRequestAsync("GetInputList", null, ct), "inputs", "inputName") is not { } inputs) return null;

        var muted = await EachAsync(inputs, async name => (Name: name, Muted: await obs.GetSourceMutedAsync(name, ct)));
        return muted.Where(m => m.Muted != null).Select(m => m.Name).ToList();
    }

    /// <summary>What lies in the scenes. A source in several scenes comes once for each.</summary>
    public static async Task<IReadOnlyList<(string Source, string Scene)>?> GetSceneSourcesAsync(this IObsService obs, CancellationToken ct = default)
    {
        if (await obs.GetSceneNamesAsync(ct) is not { } scenes) return null;

        var items = await EachAsync(scenes, async scene =>
            (Scene: scene, Sources: Names(await obs.SendRequestAsync("GetSceneItemList", new { sceneName = scene }, ct), "sceneItems", "sourceName")));
        return items.SelectMany(i => (i.Sources ?? []).Select(source => (source, i.Scene))).ToList();
    }

    /// <summary>The filters of all sources, scenes and groups.</summary>
    public static async Task<IReadOnlyList<(string Source, string Filter)>?> GetFilterNamesAsync(this IObsService obs, CancellationToken ct = default)
    {
        if (Names(await obs.SendRequestAsync("GetInputList", null, ct), "inputs", "inputName") is not { } inputs) return null;

        var owners = inputs.Concat(await obs.GetSceneNamesAsync(ct) ?? [])
            .Concat(Names(await obs.SendRequestAsync("GetGroupList", null, ct), "groups") ?? [])
            .Where(name => !name.Contains('|'))   // a key keeps "source|filter"
            .Distinct().ToList();
        var filters = await EachAsync(owners, async source =>
            (Source: source, Filters: Names(await obs.SendRequestAsync("GetSourceFilterList", new { sourceName = source }, ct), "filters", "filterName")));
        return filters.SelectMany(f => (f.Filters ?? []).Select(filter => (f.Source, filter))).ToList();
    }

    private static async Task<List<T>> EachAsync<T>(IReadOnlyList<string> names, System.Func<string, Task<T>> ask)
    {
        var answers = new List<T>(names.Count);
        foreach (var part in names.Chunk(AtOnce)) answers.AddRange(await Task.WhenAll(part.Select(ask)));
        return answers;
    }

    /// <param name="field">The field of an entry that holds its name; <c>null</c> for a list of plain texts.</param>
    private static List<string>? Names(JsonElement? reply, string list, string? field = null)
    {
        if (reply is not { ValueKind: JsonValueKind.Object } r || !r.TryGetProperty(list, out var entries) || entries.ValueKind != JsonValueKind.Array) return null;

        var names = new List<string>();
        foreach (var entry in entries.EnumerateArray())
        {
            var name = entry;
            if (field != null && (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty(field, out name))) continue;
            if (name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } text) names.Add(text);
        }
        return names;
    }
}
