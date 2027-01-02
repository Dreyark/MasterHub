using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterHub.Core.Profiles;

/// <summary>A living deck the user saved under a name (T-23), to be used again on other pages and profiles.</summary>
public sealed class ScenePreset
{
    public const int MaxNameLength = 40;
    public const int MaxCount = 40;

    public string Name { get; set; } = "";
    public DeckSceneModel Scene { get; set; } = new();

    public static bool IsNamed(ScenePreset? preset, string? name) =>
        preset != null && string.Equals(preset.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The presets that can be used, whatever a file edited by hand holds.</summary>
    public static List<ScenePreset> Valid(IEnumerable<ScenePreset>? presets) =>
        presets?.Where(p => p is { Scene: not null } && !string.IsNullOrWhiteSpace(p.Name)).ToList() ?? new List<ScenePreset>();
}

public static class ScenePresetExtensions
{
    /// <summary>The user's presets, in the order they were saved.</summary>
    public static IReadOnlyList<ScenePreset> GetScenePresets(this IProfileService profiles) => ScenePreset.Valid(profiles.GetAppSettings().ScenePresets);

    public static ScenePreset? FindScenePreset(this IProfileService profiles, string? name) =>
        profiles.GetScenePresets().FirstOrDefault(p => ScenePreset.IsNamed(p, name));

    /// <summary>Saves a scene under a name; a preset that has this name already is replaced.</summary>
    /// <returns><c>false</c> without a name, or when there are <see cref="ScenePreset.MaxCount"/> already.</returns>
    public static bool SaveScenePreset(this IProfileService profiles, string? name, DeckSceneModel scene)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0) return false;
        if (name.Length > ScenePreset.MaxNameLength) name = name[..ScenePreset.MaxNameLength].Trim();

        var presets = profiles.GetScenePresets().ToList();
        var preset = new ScenePreset { Name = name, Scene = scene.Clone() };
        int known = presets.FindIndex(p => ScenePreset.IsNamed(p, name));
        if (known >= 0) presets[known] = preset;
        else if (presets.Count >= ScenePreset.MaxCount) return false;
        else presets.Add(preset);

        Store(profiles, presets);
        return true;
    }

    public static void RemoveScenePreset(this IProfileService profiles, string? name) =>
        Store(profiles, profiles.GetScenePresets().Where(p => !ScenePreset.IsNamed(p, name)).ToList());

    private static void Store(IProfileService profiles, List<ScenePreset> presets)
    {
        var settings = profiles.GetAppSettings();
        settings.ScenePresets = presets;
        profiles.SaveAppSettings(settings);
    }
}
