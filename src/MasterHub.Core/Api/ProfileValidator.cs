using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Api;

/// <summary>
/// Checks API writes before anything is changed (all-or-nothing): control ids, action names, hotkeys, colours.
/// Everything wrong is reported at once; warnings (a label too long for the LCD) accompany a successful write.
/// </summary>
public static partial class ProfileValidator
{
    public const int KeyCount = 15;
    public const int MaxTitleLength = 64;
    public const int SoftTitleLength = 12;

    [GeneratedRegex(@"^keys\.(\d{1,2})(?::(hold|double))?$")]
    private static partial Regex KeyIdRegex();

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorRegex();

    /// <summary>Parses <c>keys.N</c>, <c>keys.N:hold</c> or <c>keys.N:double</c>; <c>null</c> when it is not a valid key id.</summary>
    public static (int Index, KeyGesture Gesture)? ParseControl(string? control)
    {
        var m = KeyIdRegex().Match(control ?? "");
        if (!m.Success) return null;
        int index = int.Parse(m.Groups[1].Value);
        if (index >= KeyCount) return null;

        var gesture = m.Groups[2].Value switch
        {
            "hold" => KeyGesture.Hold,
            "double" => KeyGesture.Double,
            _ => KeyGesture.Press
        };
        return (index, gesture);
    }

    /// <summary>The key index of a control id (<c>keys.N</c> with an optional gesture suffix); <c>null</c> when invalid.</summary>
    public static int? ParseKeyIndex(string? control) => ParseControl(control)?.Index;

    /// <param name="changes">The requested changes.</param>
    /// <param name="pageCount">How many pages the profile has (a change may name a page from 1 to this).</param>
    /// <param name="limits">Set when the change comes from an AI assistant: the rules of <see cref="AssistantGuard"/> apply on top (T-26).</param>
    public static ValidationResult Validate(IReadOnlyList<ControlChange>? changes, int pageCount = 1, AssistantLimits? limits = null)
    {
        var result = new ValidationResult();
        if (changes == null || changes.Count == 0)
        {
            result.Errors.Add("controls: at least one change is required.");
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < changes.Count; i++)
        {
            string at = $"controls[{i}]";
            if (changes[i] is not { } c)   // "controls": [null]
            {
                result.Errors.Add($"{at} is empty: a change with a 'control' is required.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(c.Control))
            {
                result.Errors.Add($"{at}.control is required.");
                continue;
            }

            if (!string.IsNullOrEmpty(c.Image) && (c.Clear || ParseControl(c.Control) is not { Gesture: KeyGesture.Press }))
                result.Errors.Add($"{at}: 'image' is the picture of a key (keys.N); it cannot go with 'clear'.");
            ValidateIcon(c, at, result);

            var other = ParseOtherControl(c.Control);
            if (ParseKeyIndex(c.Control) is null && other is null)
            {
                result.Errors.Add($"{at}.control '{c.Control}' is not a valid control id (keys.0 … keys.{KeyCount - 1}, faders.0 … faders.{FaderCount - 1}, " +
                                  $"rollers.0, rollers.1, knobs.0 … knobs.{KnobCount - 1}, dial; knobs and the dial also take :press, :hold and :double).");
                continue;
            }

            // two spellings of one control (sliders/faders, dial/dial.0, keys.3/keys.03) are still one control; the same key of another page is another one
            if (!seen.Add(other?.ToString() ?? $"{ParseControl(c.Control)} page {c.Page ?? 1}"))
                result.Errors.Add($"{at}.control '{c.Control}' appears more than once.");

            ValidateRules(c, at, result);
            ValidateTimer(c, at, result);
            if (c.Clear && c.Rules != null) result.Errors.Add($"{at}: 'clear' cannot be combined with 'rules' (it takes the rules of a key off as well).");
            if (other is { } target)
            {
                ValidateOther(c, target, at, limits, result);
                continue;
            }

            if (!string.IsNullOrEmpty(c.Color) || c.Brightness != null)
                result.Errors.Add($"{at}: 'color' and 'brightness' are for faders, knobs and the dial; a key takes backgroundColorHex and textColorHex.");
            if (SetsDialScreen(c))
                result.Errors.Add($"{at}: 'face', 'moreFaces' and 'showTimers' are about the screen of the dial, not about a key.");
            ValidateKeyLiveValue(c, at, limits, result);

            if (c.Page is { } page && (page < 1 || page > Math.Max(1, pageCount)))
                result.Errors.Add($"{at}.page {page} does not exist (the profile has {Math.Max(1, pageCount)} page(s), numbered from 1).");

            if (c.Clear)
            {
                if (!string.IsNullOrEmpty(c.Action))
                    result.Errors.Add($"{at}: 'clear' cannot be combined with 'action'.");
                if (c.Style != null)
                    result.Errors.Add($"{at}: 'clear' cannot be combined with 'style'.");
                continue;
            }

            if (c.Style != null) ValidateStyle(c.Style, $"{at}.style", result);

            // A change without an action only changes how the key looks (a label, a colour) and keeps what it does.
            if (IsLookOnly(c)) ValidateLookOnly(c, at, result);
            else ValidateAction(c, at, result);
            if (limits != null && !IsLookOnly(c) && ParseControl(c.Control) is { } parsed &&
                Enum.TryParse<DeckActionType>(c.KeyAction, ignoreCase: true, out var asked) && Enum.IsDefined(asked) && !int.TryParse(c.KeyAction, out _))
                AssistantGuard.Check(c, asked, parsed.Gesture, at, limits, result);
            if (ParseControl(c.Control) is { Gesture: not KeyGesture.Press } &&
                (c.Title != null || c.Subtitle != null || c.BackgroundColorHex != null || c.TextColorHex != null || c.Style != null))
            {
                result.Errors.Add($"{at}: title, subtitle, colours and style belong to the tap binding; '{c.Control}' only takes 'action' and 'parameter'.");
            }
            if (ParseControl(c.Control) is { Gesture: not KeyGesture.Press } && TryName<DeckActionType>(c.Action, out var bound) && bound == DeckActionType.MultiState)
                result.Errors.Add($"{at}: a MultiState action is the key itself; put it on 'keys.N', not on a hold or a double press.");
            ValidateColor(c.BackgroundColorHex, $"{at}.backgroundColorHex", result);
            ValidateColor(c.TextColorHex, $"{at}.textColorHex", result);
            ValidateText(c.Title, $"{at}.title", result);
            ValidateText(c.Subtitle, $"{at}.subtitle", result);
        }

        return result;
    }

    /// <summary>A tap-key change with no action but with something to show: the key keeps its action.</summary>
    private static bool IsLookOnly(ControlChange c) =>
        !c.Clear && string.IsNullOrWhiteSpace(c.KeyAction) && string.IsNullOrEmpty(c.Parameter) &&
        ParseControl(c.Control) is { Gesture: KeyGesture.Press } &&
        (c.Title != null || c.Subtitle != null || !string.IsNullOrEmpty(c.BackgroundColorHex) || !string.IsNullOrEmpty(c.TextColorHex) ||
         !string.IsNullOrEmpty(c.Image) || !string.IsNullOrEmpty(c.Icon) || c.Style != null || c.Rules != null);

    private static void ValidateLookOnly(ControlChange c, string at, ValidationResult result)
    {
        ValidateColor(c.BackgroundColorHex, $"{at}.backgroundColorHex", result);
        ValidateColor(c.TextColorHex, $"{at}.textColorHex", result);
        ValidateText(c.Title, $"{at}.title", result);
        ValidateText(c.Subtitle, $"{at}.subtitle", result);
    }

    /// <summary>Checks the body of <c>POST /api/lights</c>.</summary>
    public static (LightsMode Mode, string? Color, ValidationResult Result) ValidateLights(LightsRequest? request)
    {
        var result = new ValidationResult();
        if (request == null || string.IsNullOrWhiteSpace(request.Mode))
        {
            result.Errors.Add("mode is required: profile, off, color or rainbow.");
            return (LightsMode.Profile, null, result);
        }

        if (!Enum.TryParse<LightsMode>(request.Mode, ignoreCase: true, out var mode) || !Enum.IsDefined(mode) || int.TryParse(request.Mode, out _))
        {
            result.Errors.Add($"mode '{request.Mode}' is not known (profile, off, color or rainbow).");
            return (LightsMode.Profile, null, result);
        }

        if (mode == LightsMode.Color)
        {
            if (string.IsNullOrEmpty(request.Color)) result.Errors.Add("color is required for mode 'color' (a #rrggbb colour).");
            else ValidateColor(request.Color, "color", result);
        }
        else if (!string.IsNullOrEmpty(request.Color))
        {
            result.Errors.Add($"color only belongs to mode 'color', not '{request.Mode}'.");
        }

        return (mode, mode == LightsMode.Color ? request.Color : null, result);
    }

    private static void ValidateAction(ControlChange c, string at, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(c.KeyAction))
        {
            result.Errors.Add($"{at}.action is required (or set 'clear': true).");
            return;
        }

        if (!Enum.TryParse<DeckActionType>(c.KeyAction, ignoreCase: true, out var action) || !Enum.IsDefined(action) || int.TryParse(c.KeyAction, out _))
        {
            result.Errors.Add($"{at}.action '{c.Action}' is not a known action.");
            return;
        }

        if (action == DeckActionType.None)
            result.Errors.Add($"{at}.action 'None' – use 'clear': true to empty a key.");
        else if (action == DeckActionType.StreamDeckPluginAction)
            result.Errors.Add($"{at}.action 'StreamDeckPluginAction' cannot be set through the API (it needs a plugin and its settings).");

        if (action is DeckActionType.Hotkey && !IsParseableHotkey(c.Parameter))
            result.Errors.Add($"{at}.parameter '{c.Parameter}' is not a hotkey (expected e.g. 'Ctrl+Shift+M').");

        if (action is DeckActionType.HttpRequest && Actions.HttpAction.Parse(c.Parameter) == null)
            result.Errors.Add($"{at}.parameter must be '[METHOD] http(s)://… [| body]' for HttpRequest.");
        if (action is DeckActionType.LightingEffect && Actions.LightingAction.Problem(c.Parameter) is { } lightingProblem)
            result.Errors.Add($"{at}.parameter for LightingEffect: {lightingProblem}");
        if (action is DeckActionType.OpenWebsite && !IsHttpUrl(c.Parameter))
            result.Errors.Add($"{at}.parameter must be an http(s) URL for OpenWebsite.");

        if (action is DeckActionType.OpenApplication or DeckActionType.OpenFile && string.IsNullOrWhiteSpace(c.Parameter))
            result.Errors.Add($"{at}.parameter (a path) is required for {action}.");
        if (action is DeckActionType.MultiState)
            ValidateStates(c, at, result);
    }

    private static void ValidateStates(ControlChange c, string at, ValidationResult result)
    {
        var states = Actions.MultiStateModel.Parse(c.Parameter).States;
        if (states.Count is < Actions.MultiStateModel.MinStates or > Actions.MultiStateModel.MaxStates)
        {
            result.Errors.Add($"{at}.parameter for MultiState must be JSON with {Actions.MultiStateModel.MinStates}-{Actions.MultiStateModel.MaxStates} states: " +
                              "{\"states\":[{\"title\":\"On\",\"action\":\"MicMute\",\"parameter\":\"\",\"backgroundColorHex\":\"#2E7D32\"}, …]}.");
            return;
        }

        // a path would let a caller read any picture on this PC through the preview
        if (states.Any(s => s.ImagePath != null))
            result.Errors.Add($"{at}.parameter: a state picture cannot be set through the API (it is picked in Studio); leave out imagePath.");

        for (int i = 0; i < states.Count; i++)
        {
            var state = states[i];
            string where = $"{at}.parameter.states[{i}]";
            ValidateColor(state.BackgroundColorHex, $"{where}.backgroundColorHex", result);
            ValidateColor(state.TextColorHex, $"{where}.textColorHex", result);
            ValidateText(state.Title, $"{where}.title", result);
            ValidateText(state.Subtitle, $"{where}.subtitle", result);

            if (state.Action == DeckActionType.None) continue;   // a state may only show something
            if (!Enum.IsDefined(state.Action) || !Actions.MultiStateModel.CanBeStateAction(state.Action))
                result.Errors.Add($"{where}.action '{state.Action}' cannot be used inside a state.");
            else
                ValidateAction(new ControlChange { Control = c.Control, Action = state.Action.ToString(), Parameter = state.Parameter }, where, result);
        }
    }

    private static void ValidateColor(string? value, string at, ValidationResult result)
    {
        if (!string.IsNullOrEmpty(value) && !ColorRegex().IsMatch(value))
            result.Errors.Add($"{at} '{value}' is not a #rrggbb colour.");
    }

    private static void ValidateText(string? value, string at, ValidationResult result)
    {
        if (value == null) return;
        if (value.Length > MaxTitleLength)
            result.Errors.Add($"{at} is longer than {MaxTitleLength} characters.");
        else if (value.Length > SoftTitleLength)
            result.Warnings.Add($"{at} '{value}' is longer than {SoftTitleLength} characters and may be cut off on the LCD.");
    }

    /// <summary>Modifiers and one key, joined by '+': <c>Ctrl+Alt+F5</c>, <c>Win+D</c>, <c>Ctrl++</c> is not supported.</summary>
    public static bool IsParseableHotkey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(p => p.Length == 0 || p.Length > 20)) return false;

        string[] modifiers = { "ctrl", "control", "alt", "shift", "win", "windows", "cmd" };
        string key = parts[^1];
        return parts[..^1].All(p => modifiers.Contains(p.ToLowerInvariant())) && !modifiers.Contains(key.ToLowerInvariant());
    }

    private static bool IsHttpUrl(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Applies already validated changes to the profile (page 1 / the keys that the Studio edits at the top level).</summary>
    public static void Apply(ProfileModel profile, IReadOnlyList<ControlChange> changes)
    {
        profile.Keys ??= new List<KeyAssignmentModel>();
        profile.Pages ??= new List<KeyPageModel>();
        if (profile.Pages.Count == 0)
        {
            profile.Pages.Add(new KeyPageModel { PageIndex = 0, Name = DefaultNames.Page(1), Keys = new List<KeyAssignmentModel>(profile.Keys) });
        }

        foreach (var change in changes)
        {
            if (ParseOtherControl(change.Control) is { } target)
            {
                ApplyOther(profile, target, change);
                continue;
            }

            var (index, gesture) = ParseControl(change.Control)!.Value;

            // The profile keeps page 1 twice (top-level Keys and Pages[0].Keys); both must change together.
            // Any other page is only in Pages[n].
            int page = Math.Clamp(change.Page ?? 1, 1, Math.Max(1, profile.Pages.Count));
            var lists = page == 1 ? new[] { profile.Keys, profile.Pages[0].Keys } : new[] { profile.Pages[page - 1].Keys };
            foreach (var list in lists)
            {
                var key = list.FirstOrDefault(k => k.Index == index);
                if (key == null)
                {
                    key = new KeyAssignmentModel { Index = index };
                    list.Add(key);
                }

                if (gesture != KeyGesture.Press)
                {
                    ApplyGesture(key, gesture, change);
                    continue;
                }

                if (change.Clear)
                {
                    key.Action = DeckActionType.None;
                    key.ActionParameter = "";
                    key.CustomTitle = "";
                    key.TitleTypedByUser = false;
                    key.CustomSubtitle = "";
                    key.ImagePath = "";
                    key.Style = null;
                    key.LiveValue = null;
                    key.LookRules = null;
                    key.Timer = null;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(change.KeyAction))
                {
                    var before = key.Action;
                    key.Action = Enum.Parse<DeckActionType>(change.KeyAction, ignoreCase: true);
                    if (change.LiveValue != null)
                    {
                        string opens = key.LiveValue?.PressOpens ?? "";   // set in the Studio; it does not depend on the source
                        key.LiveValue = change.LiveValue.ToSettings(key.LiveValue);
                        key.LiveValue.PressOpens = opens;
                    }
                    if (change.Timer != null) key.Timer = change.Timer.ApplyTo(key.Timer);
                    key.ActionParameter = change.Parameter ?? "";
                    ActionSign.Put(key, before, change);
                }
                if (change.Title != null)
                {
                    key.CustomTitle = change.Title;
                    key.TitleTypedByUser = key.Action == DeckActionType.StreamDeckPluginAction && change.Title.Length > 0;
                }
                if (change.Subtitle != null) key.CustomSubtitle = change.Subtitle;
                if (!string.IsNullOrEmpty(change.BackgroundColorHex)) key.BackgroundColorHex = change.BackgroundColorHex;
                if (!string.IsNullOrEmpty(change.TextColorHex)) key.TextColorHex = change.TextColorHex;
                if (change.Style != null) key.Style = change.Style.ApplyTo(key.Style);
                if (change.Rules != null) key.LookRules = RulesOf(change.Rules);
                if (change.ImagePath != null)
                {
                    // a new picture is shown whole, whatever was zoomed or moved before
                    key.ImagePath = change.ImagePath;
                    (key.ImageFitMode, key.ImageScale, key.ImageOffsetX, key.ImageOffsetY) = (string.IsNullOrEmpty(change.Icon) ? "Cover" : "Contain", 100, 0, 0);
                }
            }
        }
    }

    /// <summary>Sets or clears the hold / double binding of a key (<c>keys.N:hold</c>, <c>keys.N:double</c>).</summary>
    private static void ApplyGesture(KeyAssignmentModel key, KeyGesture gesture, ControlChange change)
    {
        var binding = change.Clear
            ? null
            : new KeyGestureBinding
            {
                Action = Enum.Parse<DeckActionType>(change.Action!, ignoreCase: true),
                ActionParameter = change.Parameter ?? ""
            };

        key.Gestures ??= new KeyGestures();
        if (gesture == KeyGesture.Hold) key.Gestures.Hold = binding;
        else key.Gestures.Double = binding;

        if (key.Gestures.IsEmpty) key.Gestures = null; // a key without extra gestures stays exactly as in an old profile
    }
}
