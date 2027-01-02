namespace MasterHub.Core.Profiles;

/// <summary>
/// Model ogólnych ustawień aplikacji (autostart, zachowanie okna, język).
/// </summary>
public class AppSettingsModel
{
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = true;
    /// <summary>T-35: start MasterHub again (in the tray) after a real crash, at most 3 times in 10 minutes. The crash guard process reads this from settings.json.</summary>
    public bool RestartAfterCrash { get; set; } = true;
    /// <summary>T-35 #5: after the app has closed the keys and the dial show the deck's own animation. Off: the deck stays dark.</summary>
    public bool HandDeckBackOnExit { get; set; } = false;
    /// <summary>The last version whose "What's new" was shown (T-32). Empty on a first run: a new install is not an update.</summary>
    public string WhatsNewSeenVersion { get; set; } = "";
    /// <summary>The version that wrote these settings last (T-32): when another one starts, the state of this one is kept as a backup.</summary>
    public string LastRunVersion { get; set; } = "";
    public string LanguageCode { get; set; } = "pl";
    /// <summary>Boczny pasek nawigacji zwinięty do samych ikon (brak pola w starszym JSON = rozwinięty).</summary>
    public bool SidebarCollapsed { get; set; } = false;
    /// <summary>Globalny przełącznik Smart Profiles (automatyczne przełączanie profili wg aplikacji na pierwszym planie).</summary>
    public bool AutoSwitchProfiles { get; set; } = true;
    /// <summary>T-01: the profile to use while a call app records the microphone. Empty = off.</summary>
    public string CallProfileId { get; set; } = "";
    /// <summary>Czas przytrzymania (ms) rozpoznawany jako gest Hold klawisza.</summary>
    public int HoldDurationMs { get; set; } = 500;
    /// <summary>Maksymalny odstęp (ms) między dotknięciami podwójnego kliknięcia.</summary>
    public int DoublePressIntervalMs { get; set; } = 300;
    /// <summary>Optional folder (e.g. inside OneDrive/Dropbox) that every backup snapshot is also copied to. Empty = off.</summary>
    public string BackupMirrorPath { get; set; } = "";
    /// <summary>Reakcje diody krawędziowej podstawy na sytuacje (mikrofon wyciszony, OBS na żywo…). Domyślnie wyłączone.</summary>
    public Devices.StatusLightSettings StatusLights { get; set; } = new();
    /// <summary>Whether the setup tour (T-08) was offered / finished / dismissed. It is offered once, on a deck that has nothing set up yet.</summary>
    public Draft.TourState TourState { get; set; } = Draft.TourState.NotOffered;
    /// <summary>Prepared profiles and suggestions (T-37). Off until the user says yes; one master switch.</summary>
    public Auto.AssistSettings Assist { get; set; } = new();
    /// <summary>The update check (T-32). Off until the user turns it on and enters a repository.</summary>
    public Updates.UpdateSettings Updates { get; set; } = new();
    /// <summary>T-17 g: a fader on the main volume also shows the Windows volume popup. Off by default.</summary>
    public bool VolumeOsdForFaders { get; set; } = false;
    /// <summary>T-19: a fader or a knob shows the value it sets as a ring on the dial. Off by default.</summary>
    public bool ShowValuesOnDial { get; set; } = false;
    /// <summary>T-34 #18: a pressed key lights up in a lighter shade of its colour for a moment. Off by default.</summary>
    public bool FlashPressedKeys { get; set; } = false;
    /// <summary>P-07: the parts of a picture are sent several at a time. Off until the owner has measured that it helps on the deck.</summary>
    public bool OverlapPictures { get; set; } = false;
    /// <summary>T-23: the user's own living decks, for every profile.</summary>
    public System.Collections.Generic.List<ScenePreset> ScenePresets { get; set; } = new();
}
