using System;
using System.IO;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Obs;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>The OBS, Streamlabs and Twitch actions of T-34 #14 / #21. Each returns whether it worked, for the red corner of the key.</summary>
public partial class CanvasViewModel
{
    private async Task<bool> RunObsCommandAsync(DeckActionType action, string? parameter)
    {
        if (!_obsService.IsConnected)
        {
            var settings = _profileService.GetObsSettings();
            await _obsService.ConnectAsync(settings.Host, settings.Port, settings.Password);
        }
        if (!_obsService.IsConnected) return false;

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

    private async Task<bool> RunStreamlabsCommandAsync(DeckActionType action, string? parameter)
    {
        var profile = _profileService.GetActiveProfile();
        if (!await _streamlabsService.EnsureConnectedAsync(profile.StreamlabsHost, profile.StreamlabsPort, profile.StreamlabsApiToken)) return false;

        string name = (parameter ?? "").Trim();
        return action switch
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
    }

    private async Task<bool> ToggleShieldModeAsync(KeyItemViewModel key)
    {
        bool? active = await _twitchService.ToggleShieldModeAsync();
        if (active == null) return false;

        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            key.IsActiveToggleState = active.Value;
            RenderKeyVisual(key, sendToHardware: true);
        });
        return true;
    }
}
