using System;
using System.Linq;
using System.Text.RegularExpressions;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>
/// The colour of a status line under an integration's settings. A message is recognised by the text of its own key in the
/// language shown, so an error stays red in every language.
/// </summary>
internal static class StatusMessageTone
{
    private const string Red = "#EF4444", Green = "#10B981", Grey = "#94A3B8";

    internal static readonly string[] ErrorKeys =
    {
        "Discord_ProvideCredentials", "Discord_AuthError", "Discord_ConnectFailed", "Obs_ConnectFailed", "Obs_AutoDetectFailed",
        "Twitch_ChannelRequired", "Twitch_ConnectError", "Twitch_TestSendFailed", "Twitch_ClipFailed", "Kick_ChannelRequired",
        "Kick_ConnectError", "Kick_TestSendFailed", "Kick_ClipFailed", "JetKvm_CertChanged", "JetKvm_ActionFailed",
        "Spotify_LoginFailed", "Spotify_ActionFailed", "Spotify_UriEmpty", "Vlc_CmdFailed", "Voicemod_CmdFailed",
        "HA_ConnectFailed", "HA_TestFail", "Msg_ObsNotRunning", "Msg_VoicemodNotRunning",
        "Msg_DiscordUnreachable", "Msg_DiscordAuthRefused", "Msg_DiscordNoCode", "Msg_DiscordToken", "Msg_DiscordNoToken", "Msg_DiscordSession",
        "Msg_DiscordHandshakeEmpty", "Msg_DiscordHandshakeError", "Msg_JetKvmNoHost", "Msg_JetKvmStatusCode", "Msg_JetKvmUnreachable", "Msg_JetKvmTimeout",
        "Msg_ConnectToError", "Msg_JetKvmNeedsPassword", "Msg_JetKvmWrongPassword", "Msg_JetKvmRateLimit", "Msg_JetKvmLogin", "Msg_JetKvmDevice",
        "Msg_AuthError", "Msg_JetKvmNoRpc", "Msg_JetKvmRpcTimeout", "Msg_KickNoChannel", "Msg_KickNoClipApi", "Msg_ObsNotIdentified",
        "Msg_ObsTimeout", "Msg_ObsSocket", "Msg_ConnectError", "Msg_ObsWrongPassword", "Msg_ObsPasswordRequired", "Msg_ObsClosed",
        "Msg_ObsPasswordEmpty", "Msg_SpotifyNoClientId", "Msg_SpotifyLoginTimeout", "Msg_SpotifyState", "Msg_SpotifyDenied", "Msg_SpotifyToken",
        "Msg_SpotifyLogin", "Msg_PluginNodeOld", "Msg_PluginNoNode", "Msg_PluginNoBrowser", "Msg_PluginStartError", "Msg_PluginServer",
        "Msg_TwitchNotSignedIn", "Msg_TwitchNoScopes", "Msg_TwitchApi", "Msg_ClipError", "Msg_MarkerError", "Msg_RaidNoTarget",
        "Msg_RaidNoChannel", "Msg_RaidSelf", "Msg_RaidNoRights", "Msg_RaidNothingToCancel", "Msg_AdNoRights", "Msg_TwitchUnauthorized", "Msg_TwitchHttp",
        "Msg_VlcPassword", "Msg_HttpError", "Msg_VlcTimeout", "Msg_VlcUnreachable", "Msg_VlcError", "Msg_VoicemodUnreachable",
        "Msg_VoicemodRefused", "Msg_YouTubeNoTarget", "Msg_YouTubeError", "Msg_YouTubeNoChannel", "Msg_YouTubeHttp"
    };

    internal static readonly string[] ProgressKeys =
    {
        "Discord_WaitingAuth", "Discord_Connecting", "Obs_Connecting", "Twitch_ConnectingMsg", "Twitch_CreatingClip",
        "Kick_ConnectingMsg", "JetKvm_ConnectingMsg", "Spotify_LoginStarting", "Spotify_LoadingPlaylists", "Vlc_ConnectingMsg",
        "Vlc_RefreshingMsg", "Voicemod_ConnectingMsg", "Voicemod_RefreshingMsg", "HA_Connecting", "HA_Testing"
    };

    internal static readonly string[] SuccessKeys =
    {
        "Discord_AuthSuccess", "Discord_ConnectSuccess", "Obs_ConnectSuccess", "Obs_AutoDetected", "Twitch_ConnectedMsg",
        "Twitch_TestSentOk", "Twitch_ClipCreatedOk", "Kick_ConnectedMsg", "Kick_TestSentOk", "Kick_ClipCreatedOk",
        "JetKvm_SavedMsg", "JetKvm_ShortSentOk", "JetKvm_LongSentOk", "JetKvm_ResetSentOk", "Spotify_LoginSuccess",
        "Spotify_PlayUriSent", "Spotify_QueueSent", "Spotify_PlaylistsLoaded", "Vlc_RefreshedMsg", "Vlc_CmdPlayPauseSuccess",
        "Vlc_CmdStopSuccess", "Vlc_CmdNextSuccess", "Vlc_CmdPrevSuccess", "Vlc_CmdFullscreenSuccess", "Voicemod_RefreshedMsg",
        "Voicemod_SoundPlayedSuccess", "Voicemod_CmdVoiceToggleSuccess", "Voicemod_CmdHearToggleSuccess",
        "Voicemod_CmdMuteToggleSuccess", "Voicemod_CmdBgToggleSuccess", "HA_ConnectSuccess", "HA_TestOk",
        "Msg_JetKvmConnected", "Msg_SpotifyConnected", "Msg_VlcConnected", "Msg_VoicemodConnectedAuth", "Msg_VoicemodConnected"
    };

    // what the services themselves report is not translated yet, so it is still told apart by its words
    private static readonly string[] ErrorWords = { "error", "failed", "błąd", "nie udało", "nie można", "odrzuc", "wymaga", "niepoprawn", "brak łączności" };

    internal static string Color(string? message, string progress)
    {
        if (string.IsNullOrEmpty(message)) return Grey;
        if (IsOneOf(message, ErrorKeys)) return Red;
        if (IsOneOf(message, ProgressKeys)) return progress;
        if (IsOneOf(message, SuccessKeys)) return Green;
        return ErrorWords.Any(w => message.Contains(w, StringComparison.OrdinalIgnoreCase)) ? Red : Grey;
    }

    private static bool IsOneOf(string message, string[] keys) => keys.Any(key =>
    {
        string template = LocalizationService.Instance.GetString(key, "");
        if (template.Length == 0) return false;
        // {0} stands for whatever was filled in
        string pattern = "^" + string.Join(".*", Regex.Split(template, @"\{\d+[^}]*\}").Select(Regex.Escape)) + "$";
        return Regex.IsMatch(message, pattern, RegexOptions.Singleline);
    });
}
