using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MasterHub.Core.Api;

/// <summary>JSON conventions of the local API (camelCase, enums as strings).</summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };
}

/// <summary>
/// What the API needs from the running application and cannot do on its own (UI-thread work, the Studio's in-memory
/// state). The desktop app implements it; tests use a fake.
/// </summary>
public interface ILocalApiHost
{
    /// <summary>Activates a profile in the app (updates the Studio and the profile list). Returns <c>false</c> for an unknown id.</summary>
    bool ActivateProfile(string profileId);

    /// <summary>Saves the Studio's in-memory edits first, so an API write is never overwritten by a later autosave.</summary>
    void FlushActiveProfile();

    /// <summary>Tells the app that a profile file was changed from outside (re-applies it when it is the active one).</summary>
    void ProfileChanged(string profileId);

    /// <summary>
    /// Sets the deck's lights for now (not saved in any profile): they stay until another profile is applied or <see cref="LightsMode.Profile"/>
    /// is asked for. Returns <c>false</c> when the app cannot do it. A host that does not know lights keeps the default.
    /// </summary>
    bool SetLights(LightsMode mode, string? colorHex) => false;
}

/// <summary>What <c>POST /api/lights</c> asks the deck's lights to do.</summary>
public enum LightsMode
{
    /// <summary>Give the lights back to the active profile.</summary>
    Profile = 0,
    Off = 1,
    /// <summary>One static colour (needs <see cref="LightsRequest.Color"/>).</summary>
    Color = 2,
    Rainbow = 3
}

/// <summary>Body of <c>POST /api/lights</c>.</summary>
public sealed class LightsRequest
{
    /// <summary><c>profile</c>, <c>off</c>, <c>color</c> or <c>rainbow</c>.</summary>
    public string Mode { get; set; } = "";

    /// <summary><c>#rrggbb</c>, only with <c>color</c>.</summary>
    public string? Color { get; set; }
}

/// <summary>One requested change of one control: a key, a fader, a roller, a knob or the dial.</summary>
public sealed class ControlChange
{
    /// <summary>Control id (0-based): <c>keys.3</c>, <c>faders.0</c>, <c>knobs.1:press</c>, <c>dial</c>.</summary>
    public string Control { get; set; } = "";

    /// <summary>Remove the binding (reset the key to empty).</summary>
    public bool Clear { get; set; }

    /// <summary>A <c>DeckActionType</c> name, e.g. <c>MediaPlayPause</c>.</summary>
    public string? Action { get; set; }

    public string? Parameter { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public string? BackgroundColorHex { get; set; }
    public string? TextColorHex { get; set; }

    /// <summary>The extras of a key's look: background style, pattern, frame, badge, animation.</summary>
    public KeyStyleChange? Style { get; set; }

    /// <summary>LED colour of a fader, knob or the dial (<c>#rrggbb</c>).</summary>
    public string? Color { get; set; }

    /// <summary>LED or backlight level 0–100 of a fader, knob or the dial (the dial: 1–100).</summary>
    public int? Brightness { get; set; }

    /// <summary>What the screen of the dial shows: <c>image</c> (its picture or colour), <c>clock</c> or <c>liveValue</c>.</summary>
    public string? Face { get; set; }

    /// <summary>The source of a live value. On the dial giving it also sets <see cref="Face"/>, on a key (<c>keys.N</c>) the action LiveValue.</summary>
    public LiveValueChange? LiveValue { get; set; }

    /// <summary>The screens of the dial behind the first one, for the turn job DialFaces; replaces the ones before, an empty list removes them.</summary>
    public List<DialFaceChange>? MoreFaces { get; set; }

    /// <summary>The action of a key: a live value needs no name of its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? KeyAction => string.IsNullOrWhiteSpace(Action) && LiveValue != null && !Clear ? nameof(Actions.DeckActionType.LiveValue) : Action;

    /// <summary>"When" rules of a key, a knob or the dial; replaces the ones before, an empty list removes them.</summary>
    public List<LookRuleChange>? Rules { get; set; }

    /// <summary>The settings of a timer key; goes with one of the three timer actions.</summary>
    public TimerChange? Timer { get; set; }

    /// <summary>The dial shows the time left while a timer runs.</summary>
    public bool? ShowTimers { get; set; }

    /// <summary>1-based page of the profile the key is on; <c>null</c> = page 1.</summary>
    public int? Page { get; set; }

    /// <summary>A key's picture: the id that <c>POST /api/images</c> gave, or <c>none</c> to take it off.</summary>
    public string? Image { get; set; }

    /// <summary>A key's picture as an icon: <c>lucide:&lt;name&gt;</c>, <c>emoji:&lt;character&gt;</c>, or <c>none</c> to take it off.</summary>
    public string? Icon { get; set; }

    /// <summary><c>#rrggbb</c> of <see cref="Icon"/>; without it the icon takes the colour of the key's text.</summary>
    public string? IconColor { get; set; }

    /// <summary>The file behind <see cref="Image"/> or <see cref="Icon"/>, filled in by the server only: a client cannot name a path.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ImagePath { get; set; }
}

/// <summary>Body of <c>POST /api/images</c>: one picture, or the frames of an animation.</summary>
public sealed class ImageRequest
{
    /// <summary>SVG text, or a PNG/JPEG in base64.</summary>
    public string? Source { get; set; }

    /// <summary>2–60 frames, each like <see cref="Source"/>.</summary>
    public List<string>? Frames { get; set; }

    /// <summary>Frames a second, 1–10.</summary>
    public int? Fps { get; set; }
}

public sealed record ImageResult(string Image);

/// <summary>Body of <c>POST /api/profiles/{id}/controls</c>: all changes apply or none does.</summary>
public sealed class ControlsRequest
{
    public List<ControlChange> Controls { get; set; } = new();
}

/// <summary>Body of <c>POST /api/notify</c> and <c>POST /api/status</c>: a message on the dial.</summary>
public sealed class DialMessageRequest
{
    public string? Title { get; set; }
    public string? Text { get; set; }

    /// <summary><c>#rrggbb</c> of the ring (and, for a notification, of the base's edge).</summary>
    public string? Color { get; set; }

    /// <summary>Notifications only: how long it stays (1–60, default 5).</summary>
    public int? Seconds { get; set; }

    /// <summary>Status only: take the status off the dial.</summary>
    public bool Clear { get; set; }
}

/// <summary>Body of <c>POST /api/ask</c>: a question on the dial with its answers on the keys.</summary>
public sealed class AskRequest
{
    public string? Question { get; set; }
    public List<string> Answers { get; set; } = new();
    public string? Color { get; set; }

    /// <summary>How long the question waits (5–600, default 60).</summary>
    public int? TimeoutSeconds { get; set; }
}

/// <summary>Where a question stands: <c>pending</c>, <c>answered</c> (with the answer), <c>dismissed</c> or <c>timedout</c>.</summary>
public sealed record AskResult(string Id, string State, string? Answer = null, int? Index = null);

/// <summary>Body of <c>POST /api/profiles</c> and <c>POST /api/profiles/{id}/pages</c>.</summary>
public sealed class NameRequest
{
    public string? Name { get; set; }
}

public sealed record CreatedProfile(string Id, string Name);

/// <summary>The number of the page that was added or removed (from 1) and how many pages the profile has now.</summary>
public sealed record PageResult(int Page, int Pages);

public sealed record ApiApp(string Name, string Kind, bool IsGame, string Target);

public sealed record ApiApps(List<ApiApp> Apps);

/// <summary>Outcome of validating a set of changes.</summary>
public sealed class ValidationResult
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool IsValid => Errors.Count == 0;
}
