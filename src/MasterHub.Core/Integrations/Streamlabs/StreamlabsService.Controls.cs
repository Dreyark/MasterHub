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

    /// <summary>Flips a yes/no field on every entry of the list that has this name (all of them end up the same).</summary>
    private async Task<bool> ToggleNamedAsync(JsonElement? list, string name, string flag, string setter, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || list is not { ValueKind: JsonValueKind.Array } array) return false;

        bool? next = null;
        bool done = false;
        foreach (var entry in array.EnumerateArray())
        {
            string? resource = Text(entry, "resourceId");
            if (resource == null) continue;

            // a list entry normally carries its fields; where it does not, the object is asked for them
            JsonElement? model = entry.TryGetProperty("name", out _) && entry.TryGetProperty(flag, out _)
                ? entry
                : await ReadAsync(resource, "getModel", cancellationToken).ConfigureAwait(false);
            if (!string.Equals(Text(model, "name"), name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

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
