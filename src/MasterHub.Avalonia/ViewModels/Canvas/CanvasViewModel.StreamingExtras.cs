using System;
using System.IO;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Obs;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>The OBS and Twitch actions of T-34 #14 / #21. Each returns whether it worked, for the red corner of the key.</summary>
public partial class CanvasViewModel
{
    private async Task<bool> RunObsCommandAsync(DeckActionType action, string? parameter)
    {
        if (!await EnsureObsConnectedAsync()) return false;

        string name = (parameter ?? "").Trim();
        return action switch
        {
            DeckActionType.ObsPauseRecord => await _obsService.ToggleRecordPauseAsync(),
            DeckActionType.ObsScreenshot => await _obsService.SaveScreenshotAsync(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MasterHub"), DateTime.Now),
            DeckActionType.ObsSourceMute => await _obsService.ToggleSourceMuteAsync(name),
            DeckActionType.ObsSourceVisibility => await _obsService.ToggleSourceVisibilityAsync(name),
            DeckActionType.ObsSceneCollection => await _obsService.SetSceneCollectionAsync(name),
            DeckActionType.ObsProfile => await _obsService.SetObsProfileAsync(name),
            DeckActionType.ObsFilterToggle => await _obsService.ToggleFilterAsync(name),
            _ => false
        };
    }

    /// <summary>What OBS, Twitch or Kick reports for a key with an on/off look; <c>null</c> for any other key.</summary>
    private bool? ReportedState(DeckActionType action) => action switch
    {
        DeckActionType.ObsToggleStream => _obsService.IsStreaming,
        DeckActionType.ObsToggleRecord => _obsService.IsRecording,
        DeckActionType.ObsToggleVirtualCam => _obsService.IsVirtualCamActive,
        DeckActionType.ObsStudioModeToggle => _obsService.IsStudioModeActive,
        DeckActionType.TwitchChatEmoteOnly => _twitchService.IsEmoteOnly,
        DeckActionType.TwitchChatSubOnly => _twitchService.IsSubOnly,
        DeckActionType.TwitchChatSlowMode => _twitchService.IsSlowMode,
        DeckActionType.KickChatEmoteOnly => _kickService.IsEmoteOnly,
        DeckActionType.KickChatSubOnly => _kickService.IsSubOnly,
        DeckActionType.KickChatSlowMode => _kickService.IsSlowMode,
        _ => null
    };

    private void OnTwitchSlowModeChanged(bool enabled, int seconds) => ShowReportedState(DeckActionType.TwitchChatSlowMode);

    private void OnKickSlowModeChanged(bool enabled, int seconds) => ShowReportedState(DeckActionType.KickChatSlowMode);

    private void ShowReportedState(DeckActionType action) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        foreach (var key in Keys)
        {
            if (key.AssignedAction != action || ReportedState(action) is not { } on || key.IsActiveToggleState == on) continue;
            key.IsActiveToggleState = on;
            RenderKeyVisual(key, sendToHardware: true);
        }
    });

    /// <summary>
    /// Runs an OBS command for a key, connecting first when needed. The key's on/off look follows what OBS reports; a command that did
    /// not get through marks the key as failed.
    /// </summary>
    private void RunObs(KeyItemViewModel key, Func<Task<bool>> command)
    {
        async Task<bool> RunAsync() => await EnsureObsConnectedAsync() && await command();
        Track(key, RunAsync());
    }

    private async Task<bool> EnsureObsConnectedAsync()
    {
        if (!_obsService.IsConnected)
        {
            var settings = _profileService.GetObsSettings();
            await _obsService.ConnectAsync(settings.Host, settings.Port, settings.Password);
        }
        return _obsService.IsConnected;
    }

    private async Task<bool> ToggleShieldModeAsync(KeyItemViewModel key)
    {
        int view = _pageRenderVersion;
        bool? active = await _twitchService.ToggleShieldModeAsync();
        if (active == null) return false;

        ShowAnswer(key, view, active.Value);
        return true;
    }
}
