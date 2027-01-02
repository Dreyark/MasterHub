using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>What a turn job of a roller, a knob or the dial is called.</summary>
internal static class RollerNames
{
    /// <summary>What the inspector calls the name a job asks for.</summary>
    public static string NameLabel(RollerActionType action) => LocalizationService.Instance.GetString(
        action == RollerActionType.HomeAssistantLightBrightness ? "Slider_LightName" : "Slider_SourceName");

    public static string NameHint(RollerActionType action) => LocalizationService.Instance.GetString(
        action == RollerActionType.HomeAssistantLightBrightness ? "Knob_EntityHint" : "Slider_SourceNameHint");

    public static string Of(RollerActionType action)
    {
        var loc = LocalizationService.Instance;
        return action switch
        {
        RollerActionType.None => loc.GetString("Action_None"),
        RollerActionType.MasterVolume => loc.GetString("Roller_Volume"),
        RollerActionType.ScrollVertical => loc.GetString("Roller_ScrollV"),
        RollerActionType.ScrollHorizontal => loc.GetString("Roller_ScrollH"),
        RollerActionType.MediaTrack => loc.GetString("Roller_Media"),
        RollerActionType.RazerDpiCycle => loc.GetString("Roller_RazerDpi"),
        RollerActionType.RazerProfileCycle => loc.GetString("Roller_RazerProfiles"),
        RollerActionType.RazerPollingRateCycle => loc.GetString("Roller_RazerPolling"),
        RollerActionType.WootingProfileCycle => loc.GetString("Roller_WootingProfiles"),
        RollerActionType.DeckBrightness => loc.GetString("Roller_DeckBrightness", "Deck brightness"),
        RollerActionType.ForegroundAppVolume => loc.GetString("Roller_ForegroundApp", "Volume of the program on top"),
        RollerActionType.MediaSeek => loc.GetString("Roller_MediaSeek", "Seek (player on top)"),
        RollerActionType.Modes => loc.GetString("Roller_Modes", "Modes (press switches)"),
        RollerActionType.TimerMinutes => loc.GetString("Roller_TimerMinutes", "Timer minutes"),
        RollerActionType.DialFaces => loc.GetString("Roller_DialFaces", "Screens of the dial"),
        RollerActionType.ObsSourceVolume => loc.GetString("Fader_ObsSource", "OBS source volume"),
        RollerActionType.StreamlabsSourceVolume => loc.GetString("Fader_StreamlabsSource", "Streamlabs source volume"),
        RollerActionType.DiscordMicVolume => loc.GetString("Vol_DiscordMic", "Discord: microphone volume"),
        RollerActionType.DiscordVolume => loc.GetString("Vol_Discord", "Discord: volume of what you hear"),
        RollerActionType.SpotifyVolume => loc.GetString("Vol_Spotify", "Spotify: volume of the device it plays on"),
        RollerActionType.HomeAssistantLightBrightness => loc.GetString("Roller_HomeAssistantLightBrightness"),
        _ => action.ToString()
        };
    }
}
