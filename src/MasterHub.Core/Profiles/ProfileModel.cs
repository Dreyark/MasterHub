using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Models;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Profiles;

/// <summary>One extra gesture of a key (T-05): what a hold or a double tap does. Reuses the key's own action types and parameter string
/// (a conditional action or a multi-action is stored in <see cref="ActionParameter"/> exactly as on the key itself).</summary>
public class KeyGestureBinding
{
    public DeckActionType Action { get; set; } = DeckActionType.None;
    public string ActionParameter { get; set; } = "";
}

/// <summary>Optional extra gestures of a key. Absent (null) = the key only has its tap binding, as in every older profile.</summary>
public class KeyGestures
{
    public KeyGestureBinding? Hold { get; set; }
    public KeyGestureBinding? Double { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Hold is not { Action: not DeckActionType.None } && Double is not { Action: not DeckActionType.None };
}

public class KeyAssignmentModel
{
    public int Index { get; set; }
    public DeckActionType Action { get; set; } = DeckActionType.None;
    public KeyPressMode PressMode { get; set; } = KeyPressMode.OnPress;
    /// <summary>Opt-out of hold-to-confirm for shutdown/restart/sleep keys (one press is enough). Default: confirmation required.</summary>
    public bool SkipPowerConfirmation { get; set; } = false;

    /// <summary>T-17 f: toggle / push-to-talk / push-to-mute for mute keys (system mic, Discord, Teams).</summary>
    public Audio.MutePressMode MutePressMode { get; set; } = Audio.MutePressMode.Toggle;

    /// <summary>Hold and double-tap bindings next to the tap (<see cref="Action"/>). Null for keys that have none.</summary>
    public KeyGestures? Gestures { get; set; }

    /// <summary>How a Hotkey action is sent: Normal (virtual keys) or ForGames (scan codes held HotkeyHoldMs). T-10.</summary>
    public SystemControl.HotkeySendMode HotkeySendMode { get; set; } = SystemControl.HotkeySendMode.Normal;

    /// <summary>Hold time (ms) of the main key in ForGames mode; 0 = the default (30 ms).</summary>
    public int HotkeyHoldMs { get; set; }

    /// <summary>Source and look of a <see cref="DeckActionType.LiveValue"/> key (T-11). Tokens are never in here, only the name of the stored one.</summary>
    public LiveValues.LiveValueSettings? LiveValue { get; set; }

    /// <summary>Length / phases of a timer key (T-13). Timers themselves are volatile; only this set-up is saved.</summary>
    public Timers.TimerSettings? Timer { get; set; }

    /// <summary>File, volume, mode and device of a <see cref="DeckActionType.SoundPlay"/> key (T-14). The file path is never packed into a package.</summary>
    public Audio.SoundSettings? Sound { get; set; }

    /// <summary>"When" rules that change the key's look while a condition holds (T-12). Empty = a plain key.</summary>
    public List<Looks.KeyLookRule>? LookRules { get; set; }

    /// <summary>Background style, frame, badge and mirrored picture (T-21). Null for a key with none of these.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public KeyStyleModel? Style { get; set; }

    public string CustomTitle { get; set; } = "";

    /// <summary>
    /// The user typed <see cref="CustomTitle"/> on a plugin key, so it wins over the title the plugin sets. Missing in older profiles: their
    /// titles may have been written by the plugin itself.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool TitleTypedByUser { get; set; }

    public string CustomSubtitle { get; set; } = "";
    public string BackgroundColorHex { get; set; } = "";
    public string TextColorHex { get; set; } = "";
    public string SubtitleColorHex { get; set; } = "";
    public string ImagePath { get; set; } = "";
    public string ActiveImagePath { get; set; } = ""; // Ścieżka do grafiki dla stanu aktywnego / toggle
    public string ActiveCustomTitle { get; set; } = "";
    public string ActiveCustomSubtitle { get; set; } = "";
    public string ActiveBackgroundColorHex { get; set; } = "";
    public string ActiveTextColorHex { get; set; } = "";
    public string ActiveSubtitleColorHex { get; set; } = "";
    public string FontFamily { get; set; } = "Segoe UI";
    public int FontSize { get; set; } = 0; // 0 = Auto
    public bool IsBold { get; set; } = true;
    public bool IsItalic { get; set; } = false;
    public bool IsStrikeThrough { get; set; } = false;
    public bool IsTextWrappingEnabled { get; set; } = true;

    // Typografia i pozycja tytułu
    public string TitleFontFamily { get; set; } = "";
    public int TitleFontSize { get; set; } = 0;
    public bool TitleIsBold { get; set; } = true;
    public bool TitleIsItalic { get; set; } = false;
    public bool TitleIsStrikeThrough { get; set; } = false;
    public bool TitleIsTextWrappingEnabled { get; set; } = true;
    public string TitleAlignment { get; set; } = "Center";
    public string TitleVerticalPosition { get; set; } = "Center";
    public int TitleOffsetX { get; set; } = 0;
    public int TitleOffsetY { get; set; } = 0;

    // Typografia i pozycja podtytułu
    public string SubtitleFontFamily { get; set; } = "";
    public int SubtitleFontSize { get; set; } = 0;
    public bool SubtitleIsBold { get; set; } = false;
    public bool SubtitleIsItalic { get; set; } = false;
    public bool SubtitleIsStrikeThrough { get; set; } = false;
    public bool SubtitleIsTextWrappingEnabled { get; set; } = true;
    public string SubtitleAlignment { get; set; } = "Center";
    public string SubtitleVerticalPosition { get; set; } = "Bottom";
    public int SubtitleOffsetX { get; set; } = 0;
    public int SubtitleOffsetY { get; set; } = 0;
    public string ActionParameter { get; set; } = ""; // Np. nazwa profilu Razer lub urządzenia
    public KeyStateMode StateMode { get; set; } = KeyStateMode.Static;

    // --- ETAP 3.5: KADROWANIE I DOPASOWANIE MEDIÓW (ZOOM, PAN, FIT) ---
    public string ImageFitMode { get; set; } = "Cover";
    public int ImageScale { get; set; } = 100;
    public int ImageOffsetX { get; set; } = 0;
    public int ImageOffsetY { get; set; } = 0;
    public string ActiveImageFitMode { get; set; } = "Cover";
    public int ActiveImageScale { get; set; } = 100;
    public int ActiveImageOffsetX { get; set; } = 0;
    public int ActiveImageOffsetY { get; set; } = 0;

    // --- ETAP 1.2: SPECYFIKACJA SYSTEMU KONFIGURACJI PER KLAWISZ ---
    public string? ApplicationPath { get; set; }
    public string? ApplicationArguments { get; set; }
    public string? Url { get; set; }
    public List<string>? HotkeyKeys { get; set; }
    public List<string>? HotkeyAltKeys { get; set; }
    public string? TextContent { get; set; }
    public string? CustomIconPath { get; set; }
    public string? LabelText { get; set; }
    public string? LabelColor { get; set; }
    public bool ShowLabel { get; set; } = true;
    public List<MultiActionStepModel>? MultiActions { get; set; }

    // --- ETAP 4.4: OBS STUDIO — PRZEŁĄCZANIE SCEN ---
    public string? ObsSceneName { get; set; }

    /// <summary>The scene of a scene key. Templates, the API and MCP only write <see cref="ActionParameter"/>; old files may only have <see cref="ObsSceneName"/>.</summary>
    public string SceneToShow() => Action == DeckActionType.ObsSceneSwitch && !string.IsNullOrWhiteSpace(ActionParameter) ? ActionParameter : ObsSceneName ?? "";

    // --- ETAP 8.2: AKCJE WARUNKOWE (CONDITIONAL ACTIONS) ---
    public ConditionalActionModel? ConditionalAction { get; set; }

    // --- INTEGRACJA WTYCZEK ELGATO STREAM DECK ---
    public string? StreamDeckPluginUuid { get; set; }
    public string? StreamDeckActionUuid { get; set; }
    public string? StreamDeckSettingsJson { get; set; }
}

public class SliderAssignmentModel
{
    public int Index { get; set; }
    public AudioTargetType TargetType { get; set; } = AudioTargetType.None;
    public string TargetProcessName { get; set; } = "";
    public string DisplayTarget { get; set; } = DefaultNames.NoTarget;
    public string ColorHex { get; set; } = "#000000";
    public int Brightness { get; set; } = 0;

    /// <summary>T-18 LED level: the LED's brightness follows the fader position (the brightness above is the most it gets).</summary>
    public bool LedFollowsValue { get; set; }
}

public class RollerAssignmentModel
{
    public int Index { get; set; }
    public RollerActionType Action { get; set; } = RollerActionType.None;

    /// <summary>The name of the mixer source for ObsSourceVolume / StreamlabsSourceVolume.</summary>
    public string Parameter { get; set; } = "";
    public string ColorHex { get; set; } = "#000000";
    public int Brightness { get; set; } = 0;
}

public enum KnobLedMode
{
    Disable = 0,
    Static = 1,
    Breathing = 2,
    Strobe = 3,
    Spring = 4,
    Cycling = 5,
    Random = 6,
    Wave = 7,
    Water = 8,
    Rainbow = 9
}

public class KnobAssignmentModel
{
    public int Index { get; set; } // 0..2
    public RollerActionType RotateAction { get; set; } = RollerActionType.None;
    public DeckActionType PressAction { get; set; } = DeckActionType.None;
    public string PressActionParameter { get; set; } = "";
    /// <summary>T-05: hold and double-press of the knob's push button next to the tap (<see cref="PressAction"/>). Null = tap only, as in every older profile.</summary>
    public KeyGestures? Gestures { get; set; }

    /// <summary>T-18 LED level: for a knob that sets the main volume, the ring's brightness follows the volume (the brightness below is the most it gets).</summary>
    public bool LedFollowsValue { get; set; }

    /// <summary>T-12: "When" rules of the LED ring: while a condition holds the ring lights in the rule's colour (<c>BackgroundColorHex</c>). Null = no rules, as in every older profile.</summary>
    public List<Looks.KeyLookRule>? LookRules { get; set; }

    public KnobLedMode LedMode { get; set; } = KnobLedMode.Static;
    public string ColorHex { get; set; } = "#00E5A3";
    public int Brightness { get; set; } = 100; // 0..100
    public int Speed { get; set; } = 50; // 0..100

    /// <summary>T-17 i: the turn jobs of RotateAction = Modes ("MasterVolume, ScrollVertical, MediaTrack"), or the mixer source of ObsSourceVolume / StreamlabsSourceVolume.</summary>
    public string RotateModes { get; set; } = "";
}

/// <summary>What the screen of the dial can show (<see cref="DialAssignmentModel.DisplayWidget"/>).</summary>
public static class DialWidgets
{
    /// <summary>The picture, or the colour when there is none.</summary>
    public const string Image = "Image";
    public const string Clock = "Clock";
    public const string LiveValue = "LiveValue";

    public static readonly IReadOnlyList<string> All = new[] { Image, Clock, LiveValue };

    /// <summary>The known name for what a profile says; an unknown or missing one is <see cref="Image"/>.</summary>
    public static string Of(string? widget) => All.FirstOrDefault(w => string.Equals(w, widget, StringComparison.OrdinalIgnoreCase)) ?? Image;
}

/// <summary>One more screen of the dial, behind the first one; a turn job of the dial goes through them (T-19).</summary>
public class DialFaceModel
{
    /// <summary>One of <see cref="DialWidgets"/>. <see cref="DialWidgets.Image"/> is the dial's own picture or colour.</summary>
    public string Widget { get; set; } = DialWidgets.Clock;
    public LiveValues.LiveValueSettings? LiveValue { get; set; }
}

public class DialAssignmentModel
{
    /// <summary>How many screens can stand behind the first one.</summary>
    public const int MaxMoreFaces = 5;

    public RollerActionType RotateAction { get; set; } = RollerActionType.None;
    public DeckActionType PressAction { get; set; } = DeckActionType.None;
    public string PressActionParameter { get; set; } = "";
    /// <summary>T-05: hold and double-press of the dial's push button next to the tap (<see cref="PressAction"/>). Null = tap only, as in every older profile.</summary>
    public KeyGestures? Gestures { get; set; }

    /// <summary>T-12: "When" rules of the dial: while a condition holds the dial shows the rule's colour (<c>BackgroundColorHex</c>) when it shows a colour and not a picture. Null = no rules.</summary>
    public List<Looks.KeyLookRule>? LookRules { get; set; }

    public byte Brightness { get; set; } = 100; // 0..100
    public string ColorHex { get; set; } = "#00E5A3";
    public string? ImagePath { get; set; }
    /// <summary>What the dial shows, one of <see cref="DialWidgets"/>. Anything else counts as the picture or colour.</summary>
    public string DisplayWidget { get; set; } = DialWidgets.Image;

    /// <summary>T-11: source and look of the live value when <see cref="DisplayWidget"/> is <see cref="DialWidgets.LiveValue"/>. Tokens are never in here, only the name of the stored one.</summary>
    public LiveValues.LiveValueSettings? LiveValue { get; set; }

    /// <summary>T-19: the screens behind the first one, for <see cref="RollerActionType.DialFaces"/>. Null = only the first one.</summary>
    public List<DialFaceModel>? MoreFaces { get; set; }

    /// <summary>The live values of all screens, the first one included.</summary>
    public IEnumerable<LiveValues.LiveValueSettings> AllLiveValues() =>
        (MoreFaces ?? new()).Select(f => f?.LiveValue).Prepend(LiveValue).OfType<LiveValues.LiveValueSettings>();

    /// <summary>T-13: while a timer runs the dial shows the time left instead of its picture or colour.</summary>
    public bool ShowTimers { get; set; }

    /// <summary>T-17 i: the turn jobs of RotateAction = Modes, or the mixer source of ObsSourceVolume / StreamlabsSourceVolume.</summary>
    public string RotateModes { get; set; } = "";
}

public class SmartProfileRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string ProcessName { get; set; } = ""; // np. "obs64.exe", "spotify.exe"
    public string? WindowTitle { get; set; } // opcjonalny fragment tytułu okna
    public bool IsEnabled { get; set; } = true;

    public bool Matches(string processName, string windowTitle)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(ProcessName)) return false;

        string target = ProcessName.Trim();
        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            target = target[..^4];

        string incoming = (processName ?? "").Trim();
        if (incoming.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            incoming = incoming[..^4];

        if (!string.Equals(target, incoming, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(WindowTitle))
        {
            if (string.IsNullOrWhiteSpace(windowTitle) ||
                !windowTitle.Contains(WindowTitle, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}

public class KeyFolderModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = DefaultNames.Folder;
    public string? ParentFolderId { get; set; }
    public List<KeyAssignmentModel> Keys { get; set; } = new();

    public static KeyFolderModel Create(string name, string? parentFolderId = null)
    {
        var folder = new KeyFolderModel
        {
            Name = name,
            ParentFolderId = parentFolderId
        };

        // Automatyczny przycisk powrotu na klawiszu 0 (standard Stream Deck)
        folder.Keys.Add(new KeyAssignmentModel
        {
            Index = 0,
            Action = DeckActionType.GoBack,
            CustomTitle = DefaultNames.BackTitle,
            CustomSubtitle = DefaultNames.BackSubtitle,
            BackgroundColorHex = "#1E293B"
        });

        for (int i = 1; i < 15; i++)
        {
            folder.Keys.Add(new KeyAssignmentModel
            {
                Index = i,
                Action = DeckActionType.None,
                BackgroundColorHex = "#000000"
            });
        }

        return folder;
    }
}

public enum DeckWallpaperMode
{
    PerKey = 0,
    PanoramicDeck = 1,
    /// <summary>A moving scene behind the keys (T-23), see <see cref="DeckSceneModel"/>.</summary>
    Scene = 2
}

public class KeyPageModel : INotifyPropertyChanged
{
    private bool _isSelected;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = DefaultNames.Page(1);
    public int PageIndex { get; set; } = 0;
    public List<KeyAssignmentModel> Keys { get; set; } = new();

    public DeckWallpaperMode WallpaperMode { get; set; } = DeckWallpaperMode.PerKey;
    public string? PanoramicWallpaperPath { get; set; }
    public string PanoramicWallpaperFitMode { get; set; } = "Cover";
    /// <summary>Zoom of the whole-deck wallpaper in percent (20–400) and its move in percent of the travel (−100…100), as for the picture of a single key.</summary>
    public int PanoramicWallpaperScale { get; set; } = 100;
    public int PanoramicWallpaperOffsetX { get; set; } = 0;
    public int PanoramicWallpaperOffsetY { get; set; } = 0;

    /// <summary>The scene behind the keys when <see cref="WallpaperMode"/> is <see cref="DeckWallpaperMode.Scene"/> (T-23).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeckSceneModel? Scene { get; set; }

    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static KeyPageModel Create(int pageIndex, string? name = null)
    {
        var page = new KeyPageModel
        {
            PageIndex = pageIndex,
            Name = name ?? DefaultNames.Page(pageIndex + 1)
        };

        for (int i = 0; i < 15; i++)
        {
            page.Keys.Add(new KeyAssignmentModel
            {
                Index = i,
                Action = DeckActionType.None,
                BackgroundColorHex = "#000000"
            });
        }

        return page;
    }
}

public class ProfileModel
{
    /// <summary>
    /// Schema version of the profile file (see <c>ProfileMigrator</c>). Optional in JSON: a file without it is version 1.
    /// </summary>
    public int SchemaVersion { get; set; } = Backup.ProfileMigrator.CurrentVersion;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = DefaultNames.FirstProfile;
    public bool IsDefault { get; set; } = false;
    /// <summary>
    /// Made by the assistant for a program on this PC (T-37) and not switched on yet: its Smart Profile rules are off, so it never
    /// takes over the deck by itself. "Switch on" turns the rules on and clears this flag.
    /// </summary>
    public bool AutoMade { get; set; } = false;
    public string LedColorHex { get; set; } = "#000000";
    public int BaseBrightness { get; set; } = 0;
    /// <summary>Edge-light effect of the base for this profile (T-18); Static = the plain colour, as before.</summary>
    public Devices.LedEffect BaseLedMode { get; set; } = Devices.LedEffect.Static;
    /// <summary>Speed (0..100) of the animated edge effects.</summary>
    public int BaseLedSpeed { get; set; } = 50;
    public int KeypadBrightness { get; set; } = 100;
    public int MasterBrightness { get; set; } = 100;

    // --- ORIENTACJA I ROTACJA MODUŁÓW ---
    public DeckRotationMode RotationMode { get; set; } = DeckRotationMode.Auto;
    public int ManualRotationAngle { get; set; } = 0; // 0, 90, 180, 270

    // --- PEŁNOPANELOWY OBRAZ (CMD-03) ---
    public DeckWallpaperMode WallpaperMode { get; set; } = DeckWallpaperMode.PerKey;
    public string? PanoramicWallpaperPath { get; set; }
    public string PanoramicWallpaperFitMode { get; set; } = "Cover";
    /// <summary>Zoom of the whole-deck wallpaper in percent (20–400) and its move in percent of the travel (−100…100), as for the picture of a single key.</summary>
    public int PanoramicWallpaperScale { get; set; } = 100;
    public int PanoramicWallpaperOffsetX { get; set; } = 0;
    public int PanoramicWallpaperOffsetY { get; set; } = 0;

    /// <summary>The scene behind the keys when <see cref="WallpaperMode"/> is <see cref="DeckWallpaperMode.Scene"/> (T-23).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeckSceneModel? Scene { get; set; }

    public List<KeyAssignmentModel> Keys { get; set; } = new();
    public List<SliderAssignmentModel> Sliders { get; set; } = new();
    public List<RollerAssignmentModel> Rollers { get; set; } = new();
    public List<KnobAssignmentModel> Knobs { get; set; } = new();
    public DialAssignmentModel Dial { get; set; } = new();

    // --- ETAP 2: STRONY, FOLDERY I SMART PROFILES ---
    public List<KeyPageModel> Pages { get; set; } = new();
    public List<KeyFolderModel> Folders { get; set; } = new();
    public List<SmartProfileRule> SmartRules { get; set; } = new();

    /// <summary>The look keys start with when they get their first action (T-21 f). Null: the plain black key.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NewKeyLookModel? NewKeyLook { get; set; }

    // --- ETAP 4: INTEGRACJA OBS STUDIO ---
    public string ObsHost { get; set; } = "localhost";
    public int ObsPort { get; set; } = 4455;
    public string? ObsPassword { get; set; }
    public bool ObsAutoConnect { get; set; } = false;

    // --- ETAP 4.6 / 4.7: INTEGRACJA TWITCH CHAT ---
    public string TwitchChannel { get; set; } = "";
    public string TwitchUsername { get; set; } = "";
    public string? TwitchOAuthToken { get; set; }
    public bool TwitchAutoConnect { get; set; } = false;

    // --- ETAP 4.9: INTEGRACJA YOUTUBE LIVE ---
    public string YouTubeChannelOrVideoId { get; set; } = "";
    public string? YouTubeApiKey { get; set; }
    public bool YouTubeAutoPoll { get; set; } = false;

    // --- ETAP 4.10: INTEGRACJA STREAMLABS DESKTOP ---
    public string StreamlabsHost { get; set; } = "127.0.0.1";
    public int StreamlabsPort { get; set; } = 59650;
    public string? StreamlabsApiToken { get; set; }
    public bool StreamlabsAutoConnect { get; set; } = false;

    // --- ETAP 5.1: INTEGRACJA DISCORD LOCAL IPC ---
    public string DiscordClientId { get; set; } = "207646673902501888";
    public string? DiscordAccessToken { get; set; }
    public bool DiscordAutoConnect { get; set; } = false;

    public static ProfileModel CreateEmpty(string name, bool isDefault = false)
    {
        var p = new ProfileModel
        {
            Name = name,
            IsDefault = isDefault,
            LedColorHex = "#000000",
            BaseBrightness = 0,
            KeypadBrightness = 100,
            MasterBrightness = 100
        };

        for (int i = 0; i < 15; i++)
        {
            p.Keys.Add(new KeyAssignmentModel { Index = i, Action = DeckActionType.None, BackgroundColorHex = "#000000" });
        }

        // Zainicjalizuj pierwszą stronę z kluczami głównymi
        p.Pages.Add(new KeyPageModel
        {
            PageIndex = 0,
            Name = DefaultNames.Page(1),
            Keys = new List<KeyAssignmentModel>(p.Keys)
        });

        for (int i = 0; i < 5; i++)
        {
            p.Sliders.Add(new SliderAssignmentModel
            {
                Index = i,
                TargetType = AudioTargetType.None,
                DisplayTarget = DefaultNames.NoTarget,
                TargetProcessName = "",
                ColorHex = "#000000",
                Brightness = 0
            });
        }

        p.Rollers.Add(new RollerAssignmentModel { Index = 0, Action = RollerActionType.None, ColorHex = "#000000", Brightness = 0 });
        p.Rollers.Add(new RollerAssignmentModel { Index = 1, Action = RollerActionType.None, ColorHex = "#000000", Brightness = 0 });

        for (int i = 0; i < 3; i++)
        {
            p.Knobs.Add(new KnobAssignmentModel
            {
                Index = i,
                RotateAction = RollerActionType.None,
                PressAction = DeckActionType.None,
                // A new empty profile is a dark deck: the knob LEDs are off until the user picks a colour (picking one raises the brightness)
                LedMode = KnobLedMode.Static,
                ColorHex = "#000000",
                Brightness = 0,
                Speed = 50
            });
        }

        p.Dial = new DialAssignmentModel
        {
            RotateAction = RollerActionType.None,
            PressAction = DeckActionType.None,
            Brightness = 100,      // the backlight stays on (0 would lock the module): the dial is lit, and black
            ColorHex = "#000000",
            DisplayWidget = "Image"
        };

        return p;
    }
}
