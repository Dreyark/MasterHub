using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Streamlabs;

/// <summary>
/// The keys beyond scene switching (T-34 #21). Method and field names are those of the public API reference of Streamlabs Desktop;
/// an item of a list is called through the <c>resourceId</c> the server itself returns for it.
/// </summary>
public sealed partial class StreamlabsService
{
    private const string Streaming = "StreamingService";
    private const string Transitions = "TransitionsService";

    private readonly SemaphoreSlim _connectLock = new(1, 1);

    /// <summary>Connects when a key needs it: nothing connects to Streamlabs before that.</summary>
    public async Task<bool> EnsureConnectedAsync(string host, int port, string? apiToken, CancellationToken cancellationToken = default)
    {
        if (_disposed) return false;
        if (_isConnected) return true;

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _isConnected || await ConnectAsync(host, port, apiToken, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public Task<bool> ToggleStreamingAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(Streaming, "toggleStreaming", cancellationToken);

    public Task<bool> ToggleRecordingAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(Streaming, "toggleRecording", cancellationToken);

    public Task<bool> SaveReplayAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(Streaming, "saveReplay", cancellationToken);

    public async Task<bool> ToggleReplayBufferAsync(CancellationToken cancellationToken = default)
    {
        var model = await ReadAsync(Streaming, "getModel", cancellationToken).ConfigureAwait(false);
        string? status = Text(model, "replayBufferStatus");
        if (status == null) return false;

        return await CommandAsync(Streaming, status == "offline" ? "startReplayBuffer" : "stopReplayBuffer", cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ToggleStudioModeAsync(CancellationToken cancellationToken = default)
    {
        var model = await ReadAsync(Transitions, "getModel", cancellationToken).ConfigureAwait(false);
        bool? studio = Flag(model, "studioMode");
        if (studio == null) return false;

        return await CommandAsync(Transitions, studio.Value ? "disableStudioMode" : "enableStudioMode", cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> ExecuteTransitionAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(Transitions, "executeStudioModeTransition", cancellationToken);

    /// <summary>Shows or hides a source of the scene on air.</summary>
    public async Task<bool> ToggleSourceAsync(string name, CancellationToken cancellationToken = default)
    {
        var scene = await ReadAsync("ScenesService", "activeScene", cancellationToken).ConfigureAwait(false);
        string? sceneResource = Text(scene, "resourceId");
        if (sceneResource == null) return Refuse("[Streamlabs] The active scene cannot be read.");

        var items = await ReadAsync(sceneResource, "getItems", cancellationToken).ConfigureAwait(false);
        return await ToggleNamedAsync(items, name, "visible", "setVisibility", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Mutes or unmutes an audio source.</summary>
    public async Task<bool> ToggleMuteAsync(string name, CancellationToken cancellationToken = default)
    {
        var sources = await ReadAsync("AudioService", "getSources", cancellationToken).ConfigureAwait(false);
        return await ToggleNamedAsync(sources, name, "muted", "setMuted", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Who a name is in the mixer, so a moving fader does not ask for the whole list at every step.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _mixerNames = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> SetVolumeAsync(string name, int percent, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || !_isConnected) return false;
        name = name.Trim();

        var resources = await MixerResourcesAsync(name, cancellationToken).ConfigureAwait(false);
        if (resources.Length == 0) return Refuse($"[Streamlabs] Nothing called '{name}' was found.");

        double deflection = Math.Clamp(percent, 0, 100) / 100.0;   // the position of the mixer's own fader
        foreach (string resource in resources)
        {
            if ((await SendRpcRequestAsync(resource, "setDeflection", new object?[] { deflection }, cancellationToken).ConfigureAwait(false)).HasValue) continue;
            _mixerNames.TryRemove(name, out _);   // gone or another scene collection: looked up again next time
            return false;
        }
        return true;
    }

    public async Task<int?> GetVolumeAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || !_isConnected) return null;
        name = name.Trim();

        var resources = await MixerResourcesAsync(name, cancellationToken).ConfigureAwait(false);
        if (resources.Length == 0)
        {
            Refuse($"[Streamlabs] Nothing called '{name}' was found.");
            return null;
        }

        var model = await ReadAsync(resources[0], "getModel", cancellationToken).ConfigureAwait(false);
        if (model is { ValueKind: JsonValueKind.Object } m && m.TryGetProperty("fader", out var fader) && fader.ValueKind == JsonValueKind.Object &&
            fader.TryGetProperty("deflection", out var deflection) && deflection.ValueKind == JsonValueKind.Number)
            return (int)Math.Round(Math.Clamp(deflection.GetDouble(), 0, 1) * 100);

        _mixerNames.TryRemove(name, out _);
        return null;
    }

    private async Task<string[]> MixerResourcesAsync(string name, CancellationToken cancellationToken)
    {
        if (_mixerNames.TryGetValue(name, out var known)) return known;

        var sources = await ReadAsync("AudioService", "getSources", cancellationToken).ConfigureAwait(false);
        var found = new List<string>();
        await foreach (var (resource, _) in NamedAsync(sources, name, "name", cancellationToken).ConfigureAwait(false)) found.Add(resource);
        return found.Count == 0 ? Array.Empty<string>() : _mixerNames[name] = found.ToArray();
    }

    /// <summary>The entries of a list with this name. A list entry normally carries its fields; where it does not, the object is asked for them.</summary>
    private async IAsyncEnumerable<(string Resource, JsonElement? Model)> NamedAsync(JsonElement? list, string name, string field,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || list is not { ValueKind: JsonValueKind.Array } array) yield break;

        foreach (var entry in array.EnumerateArray())
        {
            string? resource = Text(entry, "resourceId");
            if (resource == null) continue;

            JsonElement? model = entry.TryGetProperty("name", out _) && entry.TryGetProperty(field, out _)
                ? entry
                : await ReadAsync(resource, "getModel", cancellationToken).ConfigureAwait(false);
            if (string.Equals(Text(model, "name"), name.Trim(), StringComparison.OrdinalIgnoreCase)) yield return (resource, model);
        }
    }

    /// <summary>Flips a yes/no field on every entry of the list that has this name (all of them end up the same).</summary>
    private async Task<bool> ToggleNamedAsync(JsonElement? list, string name, string flag, string setter, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || list is not { ValueKind: JsonValueKind.Array }) return false;

        bool? next = null;
        bool done = false;
        await foreach (var (resource, model) in NamedAsync(list, name, flag, cancellationToken).ConfigureAwait(false))
        {
            next ??= !(Flag(model, flag) ?? false);
            var reply = await SendRpcRequestAsync(resource, setter, new object?[] { next.Value }, cancellationToken).ConfigureAwait(false);
            if (!reply.HasValue) return false;
            done = true;
        }

        return done || Refuse($"[Streamlabs] Nothing called '{name}' was found.");
    }

    private async Task<bool> CommandAsync(string resource, string method, CancellationToken cancellationToken)
    {
        if (!_isConnected) return false;
        return (await SendRpcRequestAsync(resource, method, Array.Empty<object?>(), cancellationToken).ConfigureAwait(false)).HasValue;
    }

    private async Task<JsonElement?> ReadAsync(string resource, string method, CancellationToken cancellationToken) =>
        _isConnected ? await SendRpcRequestAsync(resource, method, Array.Empty<object?>(), cancellationToken).ConfigureAwait(false) : null;

    private bool Refuse(string message)
    {
        LogMessage?.Invoke(message);
        return false;
    }

    private static string? Text(JsonElement? element, string property) =>
        element is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static bool? Flag(JsonElement? element, string property) =>
        element is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(property, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;
}
