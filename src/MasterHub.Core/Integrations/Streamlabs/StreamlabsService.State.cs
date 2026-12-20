using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Streamlabs;

/// <summary>What the keys show: the state Streamlabs reports, read on connect and kept up to date by its events.</summary>
public sealed partial class StreamlabsService
{
    private static readonly (string Resource, string Event)[] StateEvents =
    {
        (Streaming, "streamingStatusChange"),
        (Streaming, "recordingStatusChange"),
        (Streaming, "replayBufferStatusChange"),
        (Transitions, "studioModeChanged")
    };

    private readonly object _stateLock = new();
    private StreamlabsState _state;

    public StreamlabsState State => _state;

    public event Action<StreamlabsState>? StateChanged;

    public async Task RefreshStateAsync(CancellationToken cancellationToken = default)
    {
        var streaming = await ReadAsync(Streaming, "getModel", cancellationToken).ConfigureAwait(false);
        if (Text(streaming, "streamingStatus") is { } live) Change(s => s with { Streaming = IsLive(live) });
        if (Text(streaming, "recordingStatus") is { } recording) Change(s => s with { Recording = IsRecording(recording) });
        if (Text(streaming, "replayBufferStatus") is { } replay) Change(s => s with { ReplayBuffer = IsBuffering(replay) });

        var transitions = await ReadAsync(Transitions, "getModel", cancellationToken).ConfigureAwait(false);
        if (Flag(transitions, "studioMode") is { } studio) Change(s => s with { StudioMode = studio });
    }

    /// <summary>One event of the subscriptions; the value is the new status (a word) or, for studio mode, yes/no.</summary>
    private void ApplyStateEvent(string resourceId, JsonElement data)
    {
        string? word = data.ValueKind == JsonValueKind.String ? data.GetString() : null;

        if (word != null && resourceId.EndsWith("streamingStatusChange", StringComparison.OrdinalIgnoreCase)) Change(s => s with { Streaming = IsLive(word) });
        else if (word != null && resourceId.EndsWith("recordingStatusChange", StringComparison.OrdinalIgnoreCase)) Change(s => s with { Recording = IsRecording(word) });
        else if (word != null && resourceId.EndsWith("replayBufferStatusChange", StringComparison.OrdinalIgnoreCase)) Change(s => s with { ReplayBuffer = IsBuffering(word) });
        else if (data.ValueKind is JsonValueKind.True or JsonValueKind.False && resourceId.EndsWith("studioModeChanged", StringComparison.OrdinalIgnoreCase))
            Change(s => s with { StudioMode = data.GetBoolean() });
    }

    private void Change(Func<StreamlabsState, StreamlabsState> change)
    {
        StreamlabsState next;
        lock (_stateLock)
        {
            next = change(_state);
            if (next == _state) return;
            _state = next;
        }
        StateChanged?.Invoke(next);
    }

    private static bool IsLive(string status) => status is "live" or "starting" or "reconnecting";

    private static bool IsRecording(string status) => status is "recording" or "starting";

    private static bool IsBuffering(string status) => status is "running" or "saving";
}
