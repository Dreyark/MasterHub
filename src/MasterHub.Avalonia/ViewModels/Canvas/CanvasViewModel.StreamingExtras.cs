using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Discord;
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

    /// <summary>What Windows, OBS, Discord, Twitch or Kick reports for a key with an on/off look; <c>null</c> for any other key.</summary>
    private bool? ReportedState(KeyItemViewModel key) => key.AssignedAction switch
    {
        DeckActionType.AudioOutputSwitch => _audioDevicesSeen is { } devices
            ? Core.Audio.AudioSwitchPlanner.FirstIsDefault(devices, Core.Audio.AudioSwitchParameter.Parse(key.ActionParameter)) : null,
        DeckActionType.ObsToggleStream => _obsService.IsStreaming,
        DeckActionType.ObsToggleRecord => _obsService.IsRecording,
        DeckActionType.ObsToggleVirtualCam => _obsService.IsVirtualCamActive,
        DeckActionType.ObsStudioModeToggle => _obsService.IsStudioModeActive,
        DeckActionType.ObsSceneSwitch => !string.IsNullOrWhiteSpace(key.ActionParameter) && string.Equals(key.ActionParameter, _obsService.CurrentProgramSceneName, StringComparison.OrdinalIgnoreCase),
        DeckActionType.ObsReplayToggle or DeckActionType.ObsSaveReplayBuffer => _obsService.IsReplayBufferActive,
        DeckActionType.ObsPauseRecord => _obsService.IsRecordPaused,
        DeckActionType.ObsSourceMute or DeckActionType.ObsSourceVisibility or DeckActionType.ObsFilterToggle => _obsSourceStates.GetValueOrDefault(ObsSourceOf(key)),
        DeckActionType.DiscordMuteToggle => DiscordReports ? _discordService.IsMuted : null,
        DeckActionType.DiscordDeafenToggle => DiscordReports ? _discordService.IsDeafened : null,
        DeckActionType.DiscordJoinVoiceChannel => !string.IsNullOrEmpty(_discordService.CurrentVoiceChannelId) &&
            DiscordService.ExtractChannelId(key.ActionParameter) == _discordService.CurrentVoiceChannelId,
        DeckActionType.DiscordLeaveVoiceChannel => !string.IsNullOrEmpty(_discordService.CurrentVoiceChannelId),
        DeckActionType.TwitchChatEmoteOnly => _twitchService.IsEmoteOnly,
        DeckActionType.TwitchChatSubOnly => _twitchService.IsSubOnly,
        DeckActionType.TwitchChatSlowMode => _twitchService.IsSlowMode,
        DeckActionType.TwitchChatFollowersOnly => _twitchService.IsFollowersOnly,
        DeckActionType.KickChatEmoteOnly => _kickService.IsEmoteOnly,
        DeckActionType.KickChatSubOnly => _kickService.IsSubOnly,
        DeckActionType.KickChatSlowMode => _kickService.IsSlowMode,
        DeckActionType.TwitchStartRaid or DeckActionType.TwitchCancelRaid or DeckActionType.TwitchRunCommercial or DeckActionType.KickAdBreak => CountdownOf(key) != null,
        _ => null
    };

    /// <summary>Without the connection a press sends a shortcut, and the key itself remembers what it did.</summary>
    private bool DiscordReports => _discordService.IsConnected && _discordService.IsAuthenticated;

    private void OnDiscordChannelChanged(string? channel, string? guild)
    {
        ShowReportedState(DeckActionType.DiscordJoinVoiceChannel);
        ShowReportedState(DeckActionType.DiscordLeaveVoiceChannel);
    }

    private void OnObsReplayBufferChanged(bool active)
    {
        ShowReportedState(DeckActionType.ObsReplayToggle);
        ShowReportedState(DeckActionType.ObsSaveReplayBuffer);
    }

    private void OnObsRecordPauseChanged(bool paused) => ShowReportedState(DeckActionType.ObsPauseRecord);

    private void OnTwitchSlowModeChanged(bool enabled, int seconds) => ShowReportedState(DeckActionType.TwitchChatSlowMode);

    private void OnTwitchFollowersOnlyChanged(bool enabled) => ShowReportedState(DeckActionType.TwitchChatFollowersOnly);

    private void OnKickSlowModeChanged(bool enabled, int seconds) => ShowReportedState(DeckActionType.KickChatSlowMode);

    private void ShowReportedState(DeckActionType action) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        foreach (var key in Keys)
        {
            if (key.AssignedAction != action || ReportedState(key) is not { } on || key.IsActiveToggleState == on) continue;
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
