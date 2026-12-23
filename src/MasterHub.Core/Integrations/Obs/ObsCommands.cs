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
        if (source.Length == 0) return false;
        string? sceneName = await obs.GetCurrentProgramSceneAsync(ct);
        if (string.IsNullOrEmpty(sceneName)) return false;

        var item = await obs.SendRequestAsync("GetSceneItemId", new { sceneName, sourceName = source }, ct);
        if (item == null || !item.Value.TryGetProperty("sceneItemId", out var idValue)) return false;
        int sceneItemId = idValue.GetInt32();

        var state = await obs.SendRequestAsync("GetSceneItemEnabled", new { sceneName, sceneItemId }, ct);
        if (state == null || !state.Value.TryGetProperty("sceneItemEnabled", out var enabled)) return false;

        return await obs.SendRequestAsync("SetSceneItemEnabled",
            new { sceneName, sceneItemId, sceneItemEnabled = !enabled.GetBoolean() }, ct) != null;
    }

    /// <param name="spec">"source|filter".</param>
    public static async Task<bool> ToggleFilterAsync(this IObsService obs, string spec, CancellationToken ct = default)
    {
        var parts = spec.Split('|', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;

        var state = await obs.SendRequestAsync("GetSourceFilter", new { sourceName = parts[0], filterName = parts[1] }, ct);
        if (state == null || !state.Value.TryGetProperty("filterEnabled", out var enabled)) return false;

        return await obs.SendRequestAsync("SetSourceFilterEnabled",
            new { sourceName = parts[0], filterName = parts[1], filterEnabled = !enabled.GetBoolean() }, ct) != null;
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
