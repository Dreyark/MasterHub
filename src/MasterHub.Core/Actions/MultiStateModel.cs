using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using MasterHub.Core.SystemControl;

namespace MasterHub.Core.Actions;

/// <summary>One state of a multi-state key: what the key shows and what a press does while it shows it.</summary>
public sealed class KeyStateStep
{
    private string _title = "", _subtitle = "", _background = "", _textColor = "", _parameter = "";

    public string Title { get => _title; set => _title = value ?? ""; }
    public string Subtitle { get => _subtitle; set => _subtitle = value ?? ""; }

    /// <summary><c>#rrggbb</c>; empty = the key's own colour.</summary>
    public string BackgroundColorHex { get => _background; set => _background = value ?? ""; }
    public string TextColorHex { get => _textColor; set => _textColor = value ?? ""; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeckActionType Action { get; set; } = DeckActionType.None;
    public string Parameter { get => _parameter; set => _parameter = value ?? ""; }

    /// <summary>A picture of its own for this state; none = the key's picture. A local path: the API refuses it, packages carry the file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImagePath { get => _image; set => _image = string.IsNullOrWhiteSpace(value) ? null : value; }
    private string? _image;
}

/// <summary>The states of a <see cref="DeckActionType.MultiState"/> key, kept as JSON in the key's action parameter.</summary>
public sealed class MultiStateModel
{
    public const int MinStates = 2;
    public const int MaxStates = 8;

    private static readonly JsonSerializerOptions s_json = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public List<KeyStateStep> States { get; set; } = new();

    public string ToParameterString() => JsonSerializer.Serialize(this, s_json);

    /// <returns>The model; no states when the text is not one. Never throws.</returns>
    public static MultiStateModel Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || !input.TrimStart().StartsWith('{')) return new MultiStateModel();

        try
        {
            var model = JsonSerializer.Deserialize<MultiStateModel>(input, s_json) ?? new MultiStateModel();
            model.States ??= new();
            model.States.RemoveAll(s => s == null);
            return model;
        }
        catch (JsonException)
        {
            return new MultiStateModel();
        }
    }

    /// <summary>
    /// False for what a state cannot run: actions that need settings of their own on the key (timers, live value, sound, plugin), the ones
    /// that hold states themselves, and shutting the PC or a server down, which a key that changes under the finger must not do.
    /// </summary>
    public static bool CanBeStateAction(DeckActionType action) =>
        !PowerActionGuard.IsDestructive(action) && action is not (
            DeckActionType.MultiState or DeckActionType.ConditionalAction or DeckActionType.HotkeySwitch or DeckActionType.StreamDeckPluginAction or
            DeckActionType.AppStatus or DeckActionType.LiveValue or DeckActionType.TimerCountdown or DeckActionType.TimerPomodoro or DeckActionType.TimerStopwatch or
            DeckActionType.SoundPlay or DeckActionType.DefaultNumber);
}
