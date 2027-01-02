namespace MasterHub.Core.Audio;

public enum AudioTargetType
{
    MasterPlayback,     // Główna głośność (Głośniki / Słuchawki)
    MasterRecording,    // Głośność mikrofonu
    Process,            // Konkretny proces (np. Spotify, Discord, Chrome)
    None,               // Brak powiązania
    HomeAssistantLight, // 💡 a device of Home Assistant with a level: light, volume, blind, fan, thermostat, number (once lights only)
    ForegroundApp,      // 🔊 Program na wierzchu (T-17 d)
    EverythingElse,     // 🎚 Wszystko inne – programy, których nie obsługuje żaden inny suwak profilu (T-17 h)
    ObsSource,          // 🎬 Głośność źródła w mikserze OBS; nazwa źródła w TargetProcessName (T-34 #14)
    StreamlabsSource,   // 🎬 Głośność źródła w mikserze Streamlabs Desktop (T-34 #21)
    DiscordMicVolume,   // how loud others hear you in Discord (its own setting, not the level in Windows)
    DiscordVolume,      // how loud you hear others in Discord
    SpotifyVolume       // the device Spotify plays on, also a phone or a speaker
}

public class AudioSessionItem
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public float Volume { get; set; }
    public bool IsMuted { get; set; }

    public override string ToString() => string.IsNullOrWhiteSpace(DisplayName) ? ProcessName : $"{DisplayName} ({ProcessName})";
}
