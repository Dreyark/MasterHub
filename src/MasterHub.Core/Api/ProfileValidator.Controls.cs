using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Api;

/// <summary>Which control, other than a key, an id names.</summary>
public enum ControlKind { Fader, Roller, Knob, Dial }

/// <summary>What of it: the turn or target itself, or one of the three ways to press it (knobs and the dial).</summary>
public enum ControlPart { Main, Press, Hold, Double }

public readonly record struct ControlRef(ControlKind Kind, int Index, ControlPart Part)
{
    public bool HasLed => Kind != ControlKind.Roller && Part == ControlPart.Main;   // the roller module has no LEDs
}

/// <summary>
/// The faders, rollers, knobs and the dial (T-04): <c>faders.0</c> … <c>faders.4</c>, <c>rollers.0</c>/<c>1</c>,
/// <c>knobs.0</c> … <c>knobs.2</c> and <c>dial</c> for the target or turn job, <c>:press</c>, <c>:hold</c> and <c>:double</c>
/// for the click of a knob or the dial. These belong to the profile, not to a page.
/// </summary>
public static partial class ProfileValidator
{
    public const int FaderCount = 5;
    public const int RollerCount = 2;
    public const int KnobCount = 3;

    [GeneratedRegex(@"^(?:(faders|sliders|rollers|knobs)\.(\d{1,2})|(dial)(?:\.0)?)(?::(press|hold|double))?$")]
    private static partial Regex ControlIdRegex();

    /// <summary>Parses the id of a control other than a key; <c>null</c> when there is no such control.</summary>
    public static ControlRef? ParseOtherControl(string? control)
    {
        var m = ControlIdRegex().Match(control ?? "");
        if (!m.Success) return null;

        var (kind, count) = m.Groups[1].Value switch
        {
            "faders" or "sliders" => (ControlKind.Fader, FaderCount),
            "rollers" => (ControlKind.Roller, RollerCount),
            "knobs" => (ControlKind.Knob, KnobCount),
            _ => (ControlKind.Dial, 1)
        };
        int index = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        if (index >= count) return null;

        var part = m.Groups[4].Value switch
        {
            "press" => ControlPart.Press,
            "hold" => ControlPart.Hold,
            "double" => ControlPart.Double,
            _ => ControlPart.Main
        };
        if (part != ControlPart.Main && kind is ControlKind.Fader or ControlKind.Roller) return null;
        return new ControlRef(kind, index, part);
    }

    private static void ValidateOther(ControlChange c, ControlRef target, string at, AssistantLimits? limits, ValidationResult result)
    {
        if (c.Page != null) result.Errors.Add($"{at}: '{c.Control}' is the same on every page; leave out 'page'.");
        if (c.Title != null || c.Subtitle != null || c.BackgroundColorHex != null || c.TextColorHex != null)
            result.Errors.Add($"{at}: title, subtitle, backgroundColorHex and textColorHex belong to keys, not to '{c.Control}'.");

        if (c.Style != null) result.Errors.Add($"{at}: 'style' belongs to keys, not to '{c.Control}'.");

        bool setsLight = !string.IsNullOrEmpty(c.Color) || c.Brightness != null;
        if (setsLight && !target.HasLed)
        {
            result.Errors.Add(target.Kind == ControlKind.Roller
                ? $"{at}: the rollers have no lights; leave out 'color' and 'brightness'."
                : $"{at}: 'color' and 'brightness' belong to '{c.Control.Split(':')[0]}', not to its click.");
        }
        ValidateColor(c.Color, $"{at}.color", result);

        bool setsFace = SetsFace(c);
        if (setsFace && target is not { Kind: ControlKind.Dial, Part: ControlPart.Main })
            result.Errors.Add($"{at}: 'face', 'moreFaces', 'liveValue' and 'showTimers' are about the screen of the dial; use the control id 'dial' ('liveValue' also goes on keys.N).");
        else if (setsFace) ValidateFaces(c, at, limits, result);
        int lowest = target.Kind == ControlKind.Dial ? 1 : 0;   // a dial without backlight would lock the module
        if (c.Brightness is { } b && (b < lowest || b > 100)) result.Errors.Add($"{at}.brightness must be {lowest} … 100.");

        if (c.Clear)
        {
            if (!string.IsNullOrEmpty(c.Action) || setsLight || setsFace)
                result.Errors.Add($"{at}: 'clear' cannot be combined with 'action', 'color', 'brightness', 'face', 'moreFaces', 'liveValue' or 'showTimers'.");
            return;
        }

        if (string.IsNullOrWhiteSpace(c.Action))
        {
            if (!setsLight && !setsFace && c.Rules == null) result.Errors.Add($"{at}.action is required (or set 'clear': true).");
            else if (!string.IsNullOrEmpty(c.Parameter)) result.Errors.Add($"{at}.parameter needs an 'action'.");
            return;
        }

        switch (target.Part == ControlPart.Main ? target.Kind : (ControlKind?)null)
        {
            case ControlKind.Fader: ValidateFaderTarget(c, at, result); break;
            case null: ValidateClick(c, target, at, limits, result); break;
            default: ValidateTurnJob(c, at, result); break;
        }
    }

    private static bool TryName<T>(string? text, out T value) where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value) && !int.TryParse(text, out _);

    private static void ValidateFaderTarget(ControlChange c, string at, ValidationResult result)
    {
        if (!TryName<AudioTargetType>(c.Action, out var type) || type == AudioTargetType.None)
        {
            string known = string.Join(", ", Enum.GetNames<AudioTargetType>().Where(n => n != nameof(AudioTargetType.None)));
            result.Errors.Add($"{at}.action '{c.Action}' is not a fader target ({known}; use 'clear': true to empty it).");
            return;
        }

        string? asks = type switch
        {
            AudioTargetType.Process => "a process name such as 'Spotify'",
            AudioTargetType.HomeAssistantLight => $"the entity id of a {HomeAssistantLevels.Kinds}",
            AudioTargetType.ObsSource or AudioTargetType.StreamlabsSource => "the name of an audio source in its mixer",
            _ => null
        };
        if (asks != null && string.IsNullOrWhiteSpace(c.Parameter))
            result.Errors.Add($"{at}.parameter ({asks}) is required for {type}.");
        else if (asks == null && !string.IsNullOrEmpty(c.Parameter))
            result.Errors.Add($"{at}.parameter is not used by {type}.");
        else if (type == AudioTargetType.HomeAssistantLight && !HomeAssistantLevels.Supports(c.Parameter))
            result.Errors.Add($"{at}.parameter '{c.Parameter}' is not the entity id of a {HomeAssistantLevels.Kinds}.");
    }

    private static void ValidateTurnJob(ControlChange c, string at, ValidationResult result)
    {
        if (!TryName<RollerActionType>(c.Action, out var job) || job is RollerActionType.None or RollerActionType.WindowsSensitivity)
        {
            string known = string.Join(", ", Enum.GetValues<RollerActionType>()
                .Where(v => v is not (RollerActionType.None or RollerActionType.WindowsSensitivity)));
            result.Errors.Add($"{at}.action '{c.Action}' is not a turn job ({known}; use 'clear': true to empty it).");
            return;
        }

        if (job == RollerActionType.Modes && RollerModes.Parse(c.Parameter).Count < 2)
            result.Errors.Add($"{at}.parameter must name 2–4 turn jobs for Modes, e.g. 'MasterVolume, ScrollVertical'.");
        else if (job.NeedsSource() && string.IsNullOrWhiteSpace(c.Parameter))
            result.Errors.Add($"{at}.parameter (the name of an audio source in its mixer) is required for {job}.");
        else if (job != RollerActionType.Modes && !job.TakesName() && !string.IsNullOrEmpty(c.Parameter))
            result.Errors.Add($"{at}.parameter is only used by Modes, by the volume of a mixer source and by HomeAssistantLightBrightness.");
        else if (job == RollerActionType.HomeAssistantLightBrightness && !string.IsNullOrEmpty(c.Parameter) && !HomeAssistantLevels.Supports(c.Parameter))
            result.Errors.Add($"{at}.parameter '{c.Parameter}' is not the entity id of a {HomeAssistantLevels.Kinds}.");
    }

    private static void ValidateClick(ControlChange c, ControlRef target, string at, AssistantLimits? limits, ValidationResult result)
    {
        ValidateAction(c, at, result);
        if (!TryName<DeckActionType>(c.Action, out var action)) return;

        if (action.ToString().StartsWith("Timer", StringComparison.Ordinal))
            result.Errors.Add($"{at}.action '{action}' needs a key to show the timer; put it on keys.N.");
        if (action == DeckActionType.MultiState)
            result.Errors.Add($"{at}.action 'MultiState' needs a key to show its states; put it on keys.N.");

        var gesture = target.Part switch { ControlPart.Hold => KeyGesture.Hold, ControlPart.Double => KeyGesture.Double, _ => KeyGesture.Press };
        if (limits != null) AssistantGuard.Check(c, action, gesture, at, limits, result);
    }

    private static void ApplyOther(ProfileModel profile, ControlRef target, ControlChange c)
    {
        switch (target.Kind)
        {
            case ControlKind.Fader: ApplyFader(profile, target.Index, c); break;
            case ControlKind.Roller:
                var roller = Entry(profile.Rollers ??= new(), r => r.Index == target.Index, () => new RollerAssignmentModel { Index = target.Index });
                roller.Action = c.Clear ? RollerActionType.None : Enum.Parse<RollerActionType>(c.Action!, ignoreCase: true);
                roller.Parameter = roller.Action.TakesName() ? c.Parameter ?? "" : "";
                break;
            case ControlKind.Knob: ApplyKnob(profile, target, c); break;
            default: ApplyDial(profile.Dial ??= new(), target, c); break;
        }
    }

    private static T Entry<T>(List<T> list, Func<T, bool> match, Func<T> create)
    {
        var found = list.FirstOrDefault(match);
        if (found != null) return found;

        var made = create();
        list.Add(made);
        return made;
    }

    private static void ApplyFader(ProfileModel profile, int index, ControlChange c)
    {
        var fader = Entry(profile.Sliders ??= new(), s => s.Index == index, () => new SliderAssignmentModel { Index = index });
        if (c.Clear || !string.IsNullOrWhiteSpace(c.Action))
        {
            var type = c.Clear ? AudioTargetType.None : Enum.Parse<AudioTargetType>(c.Action!, ignoreCase: true);
            fader.TargetType = type;
            fader.TargetProcessName = c.Parameter ?? "";
            fader.DisplayTarget = FaderName(type, fader.TargetProcessName);
        }

        if (!string.IsNullOrEmpty(c.Color)) fader.ColorHex = c.Color;
        fader.Brightness = LightLevel(c, fader.Brightness);
    }

    /// <summary>The name the Studio shows on the fader, as its own list would give it.</summary>
    private static string FaderName(AudioTargetType type, string process)
    {
        var loc = LocalizationService.Instance;
        return type switch
        {
            AudioTargetType.MasterPlayback => loc.GetString("Fader_Master", "Master volume"),
            AudioTargetType.MasterRecording => loc.GetString("Fader_Mic", "Microphone"),
            AudioTargetType.ForegroundApp => loc.GetString("Fader_ForegroundApp", "Program on top"),
            AudioTargetType.EverythingElse => loc.GetString("Fader_EverythingElse", "Everything else"),
            AudioTargetType.DiscordMicVolume => loc.GetString("Vol_DiscordMic", "Discord: microphone volume"),
            AudioTargetType.DiscordVolume => loc.GetString("Vol_Discord", "Discord: volume of what you hear"),
            AudioTargetType.SpotifyVolume => loc.GetString("Vol_Spotify", "Spotify: volume of the device it plays on"),
            AudioTargetType.None => loc.GetString("Slider_Unassigned", "Unassigned"),
            AudioTargetType.HomeAssistantLight => "💡 " + process,
            AudioTargetType.ObsSource => "OBS: " + process,
            AudioTargetType.StreamlabsSource => "Streamlabs: " + process,
            _ => "🎵 " + process
        };
    }

    /// <summary>A colour on a dark light also lights it, as picking a colour in the Studio does.</summary>
    private static int LightLevel(ControlChange c, int current) =>
        c.Brightness ?? (!string.IsNullOrEmpty(c.Color) && current == 0 ? 100 : current);

    private static void ApplyKnob(ProfileModel profile, ControlRef target, ControlChange c)
    {
        var knob = Entry(profile.Knobs ??= new(), k => k.Index == target.Index, () => new KnobAssignmentModel { Index = target.Index, ColorHex = "#000000", Brightness = 0 });
        if (target.Part == ControlPart.Main)
        {
            if (c.Clear) (knob.RotateAction, knob.RotateModes) = (RollerActionType.None, "");
            else if (!string.IsNullOrWhiteSpace(c.Action))
                (knob.RotateAction, knob.RotateModes) = (Enum.Parse<RollerActionType>(c.Action, ignoreCase: true), c.Parameter ?? "");

            if (!string.IsNullOrEmpty(c.Color))
            {
                knob.ColorHex = c.Color;
                if (knob.LedMode == KnobLedMode.Disable) knob.LedMode = KnobLedMode.Static;
            }
            knob.Brightness = LightLevel(c, knob.Brightness);
            if (c.Rules != null) knob.LookRules = RulesOf(c.Rules);
            return;
        }

        if (target.Part == ControlPart.Press) (knob.PressAction, knob.PressActionParameter) = Click(c);
        else knob.Gestures = WithGesture(knob.Gestures, target.Part, c);
    }

    private static void ApplyDial(DialAssignmentModel dial, ControlRef target, ControlChange c)
    {
        if (target.Part == ControlPart.Main)
        {
            if (c.Clear) (dial.RotateAction, dial.RotateModes) = (RollerActionType.None, "");
            else if (!string.IsNullOrWhiteSpace(c.Action))
                (dial.RotateAction, dial.RotateModes) = (Enum.Parse<RollerActionType>(c.Action, ignoreCase: true), c.Parameter ?? "");

            if (!string.IsNullOrEmpty(c.Color)) dial.ColorHex = c.Color;
            if (c.Brightness is { } level) dial.Brightness = (byte)level;
            if (c.Rules != null) dial.LookRules = RulesOf(c.Rules);
            ApplyFace(dial, c);
            return;
        }

        if (target.Part == ControlPart.Press) (dial.PressAction, dial.PressActionParameter) = Click(c);
        else dial.Gestures = WithGesture(dial.Gestures, target.Part, c);
    }

    private static (DeckActionType Action, string Parameter) Click(ControlChange c) =>
        c.Clear ? (DeckActionType.None, "") : (Enum.Parse<DeckActionType>(c.Action!, ignoreCase: true), c.Parameter ?? "");

    private static KeyGestures? WithGesture(KeyGestures? gestures, ControlPart part, ControlChange c)
    {
        var (action, parameter) = Click(c);
        var binding = c.Clear ? null : new KeyGestureBinding { Action = action, ActionParameter = parameter };

        gestures ??= new KeyGestures();
        if (part == ControlPart.Hold) gestures.Hold = binding;
        else gestures.Double = binding;
        return gestures.IsEmpty ? null : gestures;
    }
}
