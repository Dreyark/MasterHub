using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Obs;

/// <summary>obs-websocket v5 requests built on <see cref="IObsService.SendRequestAsync"/> (T-34 #14).</summary>
public static class ObsCommands
{
    public static async Task<bool> ToggleRecordPauseAsync(this IObsService obs, CancellationToken ct = default)
        => await obs.SendRequestAsync("ToggleRecordPause", null, ct) != null;

    public static async Task<bool> ToggleSourceMuteAsync(this IObsService obs, string source, CancellationToken ct = default)
        => source.Length > 0 && await obs.SendRequestAsync("ToggleInputMute", new { inputName = source }, ct) != null;

    /// <summary>Whether a source of the mixer is muted; <c>null</c> when OBS does not know it.</summary>
    public static async Task<bool?> GetSourceMutedAsync(this IObsService obs, string source, CancellationToken ct = default)
        => source.Length == 0 ? null : Flag(await obs.SendRequestAsync("GetInputMute", new { inputName = source }, ct), "inputMuted");

    private static bool? Flag(JsonElement? reply, string name) =>
        reply is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : null;

    /// <summary>
    /// The volume of a source in the mixer, 0–100 % of the way. The way is cubic, like a fader of a mixer: 100 % is 0 dB and
    /// the middle about -18 dB, so the lower half is still usable.
    /// </summary>
    public static async Task<bool> SetSourceVolumeAsync(this IObsService obs, string source, int percent, CancellationToken ct = default)
        => source.Length > 0 && await obs.SendRequestAsync("SetInputVolume",
            new { inputName = source, inputVolumeMul = Math.Pow(Math.Clamp(percent, 0, 100) / 100.0, 3) }, ct) != null;

    /// <summary>Where the fader of a source is, on the same 0–100 % way; more than 100 for a source above 0 dB, <c>null</c> when it cannot be read.</summary>
    public static async Task<int?> GetSourceVolumeAsync(this IObsService obs, string source, CancellationToken ct = default)
    {
        if (source.Length == 0) return null;
        var reply = await obs.SendRequestAsync("GetInputVolume", new { inputName = source }, ct);
        return reply is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("inputVolumeMul", out var mul) && mul.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(Math.Cbrt(Math.Max(0, mul.GetDouble())) * 100)
            : null;
    }

    public static async Task<bool> SetSceneCollectionAsync(this IObsService obs, string name, CancellationToken ct = default)
        => name.Length > 0 && await obs.SendRequestAsync("SetCurrentSceneCollection", new { sceneCollectionName = name }, ct) != null;

    public static async Task<bool> SetObsProfileAsync(this IObsService obs, string name, CancellationToken ct = default)
        => name.Length > 0 && await obs.SendRequestAsync("SetCurrentProfile", new { profileName = name }, ct) != null;

    /// <summary>Shows or hides a source of the scene that is on air.</summary>
    public static async Task<bool> ToggleSourceVisibilityAsync(this IObsService obs, string source, CancellationToken ct = default)
    {
        return await FindSceneItemAsync(obs, source, ct) is var (sceneName, sceneItemId, enabled) && await obs.SendRequestAsync("SetSceneItemEnabled",
            new { sceneName, sceneItemId, sceneItemEnabled = !enabled }, ct) != null;
    }

    /// <summary>Whether a source of the scene on air is shown; <c>null</c> when that scene does not have it.</summary>
    public static async Task<bool?> GetSourceVisibleAsync(this IObsService obs, string source, CancellationToken ct = default)
        => (await FindSceneItemAsync(obs, source, ct))?.Enabled;

    private static async Task<(string Scene, int Id, bool Enabled)?> FindSceneItemAsync(IObsService obs, string source, CancellationToken ct)
    {
        if (source.Length == 0) return null;
        string? sceneName = await obs.GetCurrentProgramSceneAsync(ct);
        if (string.IsNullOrEmpty(sceneName)) return null;

        var item = await obs.SendRequestAsync("GetSceneItemId", new { sceneName, sourceName = source }, ct);
        if (item == null || !item.Value.TryGetProperty("sceneItemId", out var idValue)) return null;
        int sceneItemId = idValue.GetInt32();

        return Flag(await obs.SendRequestAsync("GetSceneItemEnabled", new { sceneName, sceneItemId }, ct), "sceneItemEnabled") is { } enabled
            ? (sceneName, sceneItemId, enabled) : null;
    }

    /// <param name="spec">"source|filter".</param>
    public static async Task<bool> ToggleFilterAsync(this IObsService obs, string spec, CancellationToken ct = default)
    {
        if (await obs.GetFilterEnabledAsync(spec, ct) is not { } enabled) return false;
        var parts = spec.Split('|', 2, StringSplitOptions.TrimEntries);
        return await obs.SendRequestAsync("SetSourceFilterEnabled",
            new { sourceName = parts[0], filterName = parts[1], filterEnabled = !enabled }, ct) != null;
    }

    /// <param name="spec">"source|filter".</param>
    public static async Task<bool?> GetFilterEnabledAsync(this IObsService obs, string spec, CancellationToken ct = default)
    {
        var parts = spec.Split('|', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return null;
        return Flag(await obs.SendRequestAsync("GetSourceFilter", new { sourceName = parts[0], filterName = parts[1] }, ct), "filterEnabled");
    }

    /// <summary>A PNG of the scene on air. OBS writes the file, so the folder is one of the PC that runs OBS.</summary>
    public static async Task<bool> SaveScreenshotAsync(this IObsService obs, string folder, DateTime now, CancellationToken ct = default)
    {
        string? scene = await obs.GetCurrentProgramSceneAsync(ct);
        if (string.IsNullOrEmpty(scene)) return false;

        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }

        string file = Path.Combine(folder, $"obs-{now:yyyy-MM-dd_HH-mm-ss-fff}.png");
        return await obs.SendRequestAsync("SaveSourceScreenshot",
            new { sourceName = scene, imageFormat = "png", imageFilePath = file }, ct) != null;
    }
}
