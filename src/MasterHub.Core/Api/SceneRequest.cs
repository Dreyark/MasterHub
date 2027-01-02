using System;
using System.Collections.Generic;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Api;

/// <summary>
/// Body of <c>POST /api/profiles/{id}/scene</c> (T-23): sets, changes or takes off the living deck. It is saved in the profile, unlike
/// <c>/api/lights</c>. What is left out stays as it is.
/// </summary>
public sealed class SceneRequest
{
    /// <summary>1-based page; <c>null</c> = every page of the profile.</summary>
    public int? Page { get; set; }

    /// <summary>Take the scene off: the wallpaper the page had, or plain keys, come back.</summary>
    public bool Clear { get; set; }

    /// <summary>A <see cref="DeckSceneKind"/> name. Without it only pages that show a scene already are changed.</summary>
    public string? Kind { get; set; }

    /// <summary>The name of a scene the user saved. It stands in for <see cref="Kind"/>; whatever else is given changes it.</summary>
    public string? Preset { get; set; }

    /// <summary><c>#rrggbb</c>, or <c>none</c> for the scene's own colour.</summary>
    public string? Color { get; set; }

    /// <summary>Percent, <see cref="DeckSceneModel.MinPercent"/>–<see cref="DeckSceneModel.MaxPercent"/>.</summary>
    public int? Speed { get; set; }

    /// <summary>Percent, <see cref="DeckSceneModel.MinPercent"/>–<see cref="DeckSceneModel.MaxPercent"/>.</summary>
    public int? Density { get; set; }

    public bool? Ripples { get; set; }
    public bool? LightsFollow { get; set; }

    /// <summary>The busier the processor, the faster it moves.</summary>
    public bool? FollowsLoad { get; set; }

    /// <summary>It takes the main colour of the cover of what is played.</summary>
    public bool? FollowsCover { get; set; }

    /// <summary>The scene after this (validated) change.</summary>
    /// <param name="preset">The scene that <see cref="Preset"/> names.</param>
    internal DeckSceneModel ApplyTo(DeckSceneModel? shown, DeckSceneModel? preset = null)
    {
        var scene = (preset ?? shown)?.Clone() ?? new DeckSceneModel();
        if (Kind != null)
        {
            var kind = Enum.Parse<DeckSceneKind>(Kind, ignoreCase: true);
            if (kind != scene.Kind) scene.ColorHex = "";   // the colour was chosen for the other scene
            scene.Kind = kind;
        }
        if (Color != null) scene.ColorHex = KeyStyleChange.IsNone(Color) ? "" : Color;
        if (Speed is { } speed) scene.Speed = speed;
        if (Density is { } density) scene.Density = density;
        if (Ripples is { } ripples) scene.Ripples = ripples;
        if (LightsFollow is { } follow) scene.LightsFollow = follow;
        if (FollowsLoad is { } load) scene.FollowsLoad = load;
        if (FollowsCover is { } cover) scene.FollowsCover = cover;
        return scene;
    }
}

/// <summary>How many pages were changed.</summary>
public sealed record SceneResult(int Pages);

public static partial class ProfileValidator
{
    /// <summary>Everything wrong with a scene request, except whether its page exists.</summary>
    public static List<string> ValidateScene(SceneRequest request)
    {
        var result = new ValidationResult();
        bool changes = request.Kind != null || request.Color != null || request.Speed != null || request.Density != null ||
                       request.Ripples != null || request.LightsFollow != null || request.FollowsLoad != null || request.FollowsCover != null ||
                       request.Preset != null;

        if (request.Clear && changes) result.Errors.Add("'clear' takes the scene off; it cannot be combined with other changes.");
        if (!request.Clear && !changes) result.Errors.Add("nothing to change: give kind, preset, color, speed, density, ripples, lightsFollow, followsLoad or followsCover, or 'clear': true.");
        if (request.Kind != null && request.Preset != null) result.Errors.Add("give 'kind' or 'preset', not both.");

        ValidateName<DeckSceneKind>(request.Kind, "kind", result);
        if (request.Color != null && !KeyStyleChange.IsNone(request.Color) && !ColorRegex().IsMatch(request.Color))
            result.Errors.Add($"color '{request.Color}' is not a #rrggbb colour (or 'none').");
        ValidatePercent(request.Speed, "speed", result);
        ValidatePercent(request.Density, "density", result);
        return result.Errors;
    }

    private static void ValidatePercent(int? value, string at, ValidationResult result)
    {
        if (value is < DeckSceneModel.MinPercent or > DeckSceneModel.MaxPercent)
            result.Errors.Add($"{at} must be {DeckSceneModel.MinPercent}–{DeckSceneModel.MaxPercent} percent.");
    }
}
