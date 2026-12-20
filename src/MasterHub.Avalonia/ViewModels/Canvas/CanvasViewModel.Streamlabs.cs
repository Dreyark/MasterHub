using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.SystemControl;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Streamlabs Desktop: running a key and showing on the keys what the program reports.</summary>
public partial class CanvasViewModel
{
    private Task<bool> EnsureStreamlabsConnectedAsync()
    {
        var settings = _profileService.GetStreamlabsSettings();
        return _streamlabsService.EnsureConnectedAsync(settings.Host, settings.Port, settings.ApiToken);
    }

    private async Task<bool> RunStreamlabsCommandAsync(DeckActionType action, string? parameter)
    {
        if (!await EnsureStreamlabsConnectedAsync()) return false;

        string name = (parameter ?? "").Trim();
        bool done = action switch
        {
            DeckActionType.StreamlabsSceneSwitch => await _streamlabsService.SwitchSceneAsync(name),
            DeckActionType.StreamlabsStreamToggle => await _streamlabsService.ToggleStreamingAsync(),
            DeckActionType.StreamlabsRecordToggle => await _streamlabsService.ToggleRecordingAsync(),
            DeckActionType.StreamlabsReplayToggle => await _streamlabsService.ToggleReplayBufferAsync(),
            DeckActionType.StreamlabsReplaySave => await _streamlabsService.SaveReplayAsync(),
            DeckActionType.StreamlabsStudioMode => await _streamlabsService.ToggleStudioModeAsync(),
            DeckActionType.StreamlabsTransition => await _streamlabsService.ExecuteTransitionAsync(),
            DeckActionType.StreamlabsSourceToggle => await _streamlabsService.ToggleSourceAsync(name),
            DeckActionType.StreamlabsMuteToggle => await _streamlabsService.ToggleMuteAsync(name),
            _ => false
        };

        if (done) await _streamlabsService.RefreshStateAsync();   // the events say it too; this is for the case they do not
        return done;
    }

    private void OnStreamlabsStateChanged(StreamlabsState state) => Dispatcher.UIThread.Post(ApplyStreamlabsState);

    private void OnStreamlabsSceneChanged(string scene) => Dispatcher.UIThread.Post(ApplyStreamlabsState);

    /// <summary>Puts the reported state on the keys of the current view; also called when another view is shown.</summary>
    private void ApplyStreamlabsState()
    {
        foreach (var key in Keys)
        {
            bool? on = StreamlabsKeyState(key);
            if (on == null || key.IsActiveToggleState == on) continue;

            key.IsActiveToggleState = on.Value;
            if (!_isApplyingProfile) RenderKeyVisual(key, sendToHardware: true);
        }
    }

    /// <summary>Null for a key that shows no Streamlabs state.</summary>
    private bool? StreamlabsKeyState(KeyItemViewModel key) => key.AssignedAction switch
    {
        DeckActionType.StreamlabsStreamToggle => _streamlabsService.State.Streaming,
        DeckActionType.StreamlabsRecordToggle => _streamlabsService.State.Recording,
        DeckActionType.StreamlabsReplayToggle => _streamlabsService.State.ReplayBuffer,
        DeckActionType.StreamlabsStudioMode => _streamlabsService.State.StudioMode,
        DeckActionType.StreamlabsSceneSwitch => _streamlabsService.IsConnected &&
            string.Equals(key.ActionParameter, _streamlabsService.ActiveSceneName, StringComparison.OrdinalIgnoreCase),
        _ => null
    };

    /// <summary>A key that shows a state needs the connection before it is pressed; only tried while Streamlabs runs.</summary>
    private void ConnectStreamlabsForShownKeys()
    {
        if (_streamlabsService.IsConnected || !Keys.Any(k => StreamlabsKeyState(k) != null)) return;

        var settings = _profileService.GetStreamlabsSettings();
        bool local = settings.Host is "127.0.0.1" or "localhost" or "::1";
        _ = Task.Run(async () =>
        {
            try
            {
                if (local && !ProcessHelper.IsAnyProcessRunning("Streamlabs Desktop", "Streamlabs OBS")) return;
                await _streamlabsService.EnsureConnectedAsync(settings.Host, settings.Port, settings.ApiToken);
            }
            catch (Exception swallowed) { AppLog.Ignored(swallowed); }
        });
    }
}
