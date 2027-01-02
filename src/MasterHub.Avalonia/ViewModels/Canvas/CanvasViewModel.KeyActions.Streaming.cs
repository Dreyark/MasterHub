using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Media;
using MasterHub.Core.Models;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Canvas;

public partial class CanvasViewModel
{
    private bool TryExecuteObsAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // OBS Studio
            case DeckActionType.ObsToggleStream:
                RunObs(key, () => _obsService.ToggleStreamAsync());
                break;
            case DeckActionType.ObsStartStream:
                RunObs(key, () => _obsService.StartStreamAsync());
                break;
            case DeckActionType.ObsStopStream:
                RunObs(key, () => _obsService.StopStreamAsync());
                break;
            case DeckActionType.ObsToggleRecord:
                RunObs(key, () => _obsService.ToggleRecordAsync());
                break;
            case DeckActionType.ObsStartRecord:
                RunObs(key, () => _obsService.StartRecordAsync());
                break;
            case DeckActionType.ObsStopRecord:
                RunObs(key, () => _obsService.StopRecordAsync());
                break;
            case DeckActionType.ObsToggleVirtualCam:
                RunObs(key, () => _obsService.ToggleVirtualCamAsync());
                break;
            case DeckActionType.ObsReplayToggle:
                RunObs(key, () => _obsService.ToggleReplayBufferAsync());
                break;
            case DeckActionType.ObsSaveReplayBuffer:
                RunObs(key, () => _obsService.SaveReplayBufferAsync());
                break;
            case DeckActionType.ObsSceneSwitch:
                if (!string.IsNullOrWhiteSpace(key.ActionParameter))
                    RunObs(key, () => _obsService.SetCurrentProgramSceneAsync(key.ActionParameter));
                break;
            case DeckActionType.ObsStudioModeToggle:
                RunObs(key, () => _obsService.ToggleStudioModeAsync());
                break;
            case DeckActionType.ObsTriggerTransition:
                RunObs(key, () => _obsService.TriggerStudioModeTransitionAsync());
                break;
            case DeckActionType.ObsPauseRecord:
            case DeckActionType.ObsScreenshot:
            case DeckActionType.ObsSourceMute:
            case DeckActionType.ObsSourceVisibility:
            case DeckActionType.ObsSceneCollection:
            case DeckActionType.ObsProfile:
            case DeckActionType.ObsFilterToggle:
                Track(key, RunObsCommandAsync(key.AssignedAction, key.ActionParameter));
                break;

            default:
                return false;
        }

        return true;
    }

    private bool TryExecuteTwitchAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // Twitch Chat & Helix (the look of a chat-mode key follows the state the service reports)
            case DeckActionType.TwitchChatEmoteOnly:
                Track(key, _twitchService.ToggleEmoteOnlyAsync());
                break;
            case DeckActionType.TwitchChatSlowMode:
                {
                    int secs = int.TryParse(key.ActionParameter, out int s) && s > 0 ? s : 30;
                    Track(key, _twitchService.ToggleSlowModeAsync(secs));
                }
                break;
            case DeckActionType.TwitchChatSubOnly:
                Track(key, _twitchService.ToggleSubOnlyAsync());
                break;
            case DeckActionType.TwitchChatFollowersOnly:
                Track(key, _twitchService.ToggleFollowersOnlyAsync(int.TryParse(key.ActionParameter, out int followed) ? followed : 0));
                break;
            case DeckActionType.TwitchSnoozeAd:
                Track(key, _twitchService.SnoozeNextAdAsync());
                break;
            case DeckActionType.TwitchClearChat:
                Track(key, _twitchService.ClearChatAsync());
                break;
            case DeckActionType.TwitchSendMessage:
                if (!string.IsNullOrWhiteSpace(key.ActionParameter))
                    Track(key, _twitchService.SendChatMessageAsync(key.ActionParameter));
                break;
            case DeckActionType.TwitchCreateClip:
                Track(key, _twitchService.CreateClipAsync());
                break;
            case DeckActionType.TwitchCreateMarker:
                Track(key, _twitchService.CreateStreamMarkerAsync(key.ActionParameter));
                break;
            case DeckActionType.TwitchStartRaid:
                PressRaid(key);
                break;
            case DeckActionType.TwitchCancelRaid:
                Track(key, _twitchService.CancelRaidAsync());
                break;
            case DeckActionType.TwitchShieldMode:
                Track(key, ToggleShieldModeAsync(key));
                break;
            case DeckActionType.TwitchSetTitle:
                Track(key, _twitchService.SetStreamTitleAsync(key.ActionParameter));
                break;
            case DeckActionType.TwitchSetCategory:
                Track(key, _twitchService.SetStreamCategoryAsync(key.ActionParameter));
                break;
            case DeckActionType.TwitchRunCommercial:
                {
                    int commSecs = int.TryParse(key.ActionParameter, out int cs) && cs > 0 ? cs : 30;
                    Track(key, _twitchService.StartCommercialAsync(commSecs));
                }
                break;

            default:
                return false;
        }

        return true;
    }

    private bool TryExecuteKickAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // Kick Chat & Actions (the look follows the service here too)
            case DeckActionType.KickChatEmoteOnly:
                Track(key, _kickService.ToggleEmoteOnlyAsync(), ServiceText.Of("KickNoChatApi"));
                break;
            case DeckActionType.KickChatSlowMode:
                {
                    int secs = int.TryParse(key.ActionParameter, out int s) && s > 0 ? s : 30;
                    Track(key, _kickService.ToggleSlowModeAsync(secs), ServiceText.Of("KickNoChatApi"));
                }
                break;
            case DeckActionType.KickChatSubOnly:
                Track(key, _kickService.ToggleSubOnlyAsync(), ServiceText.Of("KickNoChatApi"));
                break;
            case DeckActionType.KickClearChat:
                Track(key, _kickService.ClearChatAsync(), ServiceText.Of("KickNoChatApi"));
                break;
            case DeckActionType.KickSendMessage:
                if (!string.IsNullOrWhiteSpace(key.ActionParameter))
                    Track(key, _kickService.SendChatMessageAsync(key.ActionParameter));
                break;
            case DeckActionType.KickCreateClip:
                Track(key, _kickService.CreateClipAsync());
                break;
            case DeckActionType.KickSetTitle:
                Track(key, _kickService.SetStreamTitleAsync(key.ActionParameter));
                break;
            case DeckActionType.KickSetCategory:
                Track(key, _kickService.SetStreamCategoryAsync(key.ActionParameter));
                break;
            case DeckActionType.KickAdBreak:
                Track(key, _kickService.RunAdBreakAsync(int.TryParse(key.ActionParameter, out int adSeconds) && adSeconds > 0 ? adSeconds : 30));
                break;

            default:
                return false;
        }

        return true;
    }

    private bool TryExecuteStreamingAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // Streaming (YouTube & Streamlabs)
            case DeckActionType.YouTubeLiveViewers:
                Track(key, RefreshViewersAsync(key), ServiceText.Of("YouTubeNoViewers"));
                break;
            case DeckActionType.StreamlabsSceneSwitch:
                if (!string.IsNullOrWhiteSpace(key.ActionParameter))
                    Track(key, RunStreamlabsCommandAsync(key.AssignedAction, key.ActionParameter));
                break;
            case DeckActionType.StreamlabsStreamToggle:
            case DeckActionType.StreamlabsRecordToggle:
            case DeckActionType.StreamlabsReplayToggle:
            case DeckActionType.StreamlabsReplaySave:
            case DeckActionType.StreamlabsStudioMode:
            case DeckActionType.StreamlabsTransition:
            case DeckActionType.StreamlabsSourceToggle:
            case DeckActionType.StreamlabsMuteToggle:
                Track(key, RunStreamlabsCommandAsync(key.AssignedAction, key.ActionParameter));
                break;

            default:
                return false;
        }

        return true;
    }

    private bool TryExecuteDiscordAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // Discord
            case DeckActionType.DiscordMuteToggle:
                var dcMuteCfg = _profileService.GetDiscordSettings();
                if (dcMuteCfg.UseRpc && _discordService.IsConnected && _discordService.IsAuthenticated)
                {
                    Track(key, _discordService.ToggleMuteAsync());
                }
                else
                {
                    string hotkey = !string.IsNullOrWhiteSpace(dcMuteCfg.MuteHotkey) ? dcMuteCfg.MuteHotkey : "Ctrl+Shift+M";
                    _systemControl.SendHotkey(hotkey);
                    key.IsActiveToggleState = !key.IsActiveToggleState;
                    RenderKeyVisual(key, sendToHardware: true);
                }
                break;
            case DeckActionType.DiscordDeafenToggle:
                var dcDeafenCfg = _profileService.GetDiscordSettings();
                if (dcDeafenCfg.UseRpc && _discordService.IsConnected && _discordService.IsAuthenticated)
                {
                    Track(key, _discordService.ToggleDeafenAsync());
                }
                else
                {
                    string hotkey = !string.IsNullOrWhiteSpace(dcDeafenCfg.DeafenHotkey) ? dcDeafenCfg.DeafenHotkey : "Ctrl+Shift+D";
                    _systemControl.SendHotkey(hotkey);
                    key.IsActiveToggleState = !key.IsActiveToggleState;
                    RenderKeyVisual(key, sendToHardware: true);
                }
                break;
            case DeckActionType.DiscordCameraToggle:
                // Discord RPC nie udostępnia komendy kamery (TOGGLE_VIDEO nie istnieje) - zawsze skrót klawiszowy.
                var dcCamCfg = _profileService.GetDiscordSettings();
                _systemControl.SendHotkey(!string.IsNullOrWhiteSpace(dcCamCfg.CameraHotkey) ? dcCamCfg.CameraHotkey : "Ctrl+Shift+O");
                key.IsActiveToggleState = !key.IsActiveToggleState;
                RenderKeyVisual(key, sendToHardware: true);
                break;

            case DeckActionType.DiscordScreenShareToggle:
                // Discord RPC nie udostępnia komendy Go Live / screen share (TOGGLE_SCREENSHARE nie istnieje) - skrót klawiszowy.
                var dcShareCfg = _profileService.GetDiscordSettings();
                _systemControl.SendHotkey(!string.IsNullOrWhiteSpace(dcShareCfg.ScreenShareHotkey) ? dcShareCfg.ScreenShareHotkey : "Ctrl+Shift+S");
                key.IsActiveToggleState = !key.IsActiveToggleState;
                RenderKeyVisual(key, sendToHardware: true);
                break;

            case DeckActionType.DiscordPushToTalk:
                // Obsługiwane bezpośrednio w OnKeyStateChanged (press / release)
                break;
            case DeckActionType.DiscordLeaveVoiceChannel:
                Track(key, _discordService.LeaveVoiceChannelAsync());
                break;
            case DeckActionType.DiscordJoinVoiceChannel:
                if (!string.IsNullOrWhiteSpace(key.ActionParameter))
                {
                    var (guildId, channelId) = DiscordService.ExtractGuildAndChannelId(key.ActionParameter);
                    string targetChannel = channelId ?? key.ActionParameter.Trim();
                    string targetGuild = !string.IsNullOrWhiteSpace(guildId) ? guildId : "@me";

                    if (_discordService.IsConnected && _discordService.IsAuthenticated)
                    {
                        Track(key, _discordService.SelectVoiceChannelAsync(targetChannel));
                    }

                    // Natywny protokół URI discord:// natychmiast przenosi i dołącza do kanału w aplikacji Discord Desktop
                    try
                    {
                        Process.Start(new ProcessStartInfo($"discord://-/channels/{targetGuild}/{targetChannel}") { UseShellExecute = true });
                    }
                    catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                }
                break;

            default:
                return false;
        }

        return true;
    }

    private bool TryExecuteTeamsAction(KeyItemViewModel key)
    {
        switch (key.AssignedAction)
        {
            // MS Teams
            case DeckActionType.TeamsMuteToggle:
                Track(key, _teamsService.ToggleMuteAsync());
                break;
            case DeckActionType.TeamsCameraToggle:
                Track(key, _teamsService.ToggleCameraAsync());
                break;
            case DeckActionType.TeamsRaiseHand:
                Track(key, _teamsService.ToggleRaiseHandAsync());
                break;
            case DeckActionType.TeamsLeaveMeeting:
                Track(key, _teamsService.LeaveMeetingAsync());
                break;

            default:
                return false;
        }

        return true;
    }
}
