using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Api;

/// <summary><c>POST /api/profiles/{id}/scene</c>: the living deck behind the keys of a page or of the whole profile (T-23).</summary>
public sealed partial class LocalApiServer
{
    private (int Status, object? Payload) PostScene(ProfileModel profile, string? body)
    {
        if (!TryRead<SceneRequest>(body, out var request, out var bad)) return bad;
        var errors = ProfileValidator.ValidateScene(request);
        if (errors.Count > 0) return Invalid(errors);

        var preset = request.Preset == null ? null : _profiles.FindScenePreset(request.Preset);
        if (request.Preset != null && preset == null)
        {
            string known = string.Join(", ", _profiles.GetScenePresets().Select(p => $"\"{p.Name}\""));
            return Invalid(new List<string> { $"there is no saved scene \"{request.Preset}\" ({(known.Length == 0 ? "none is saved" : "saved: " + known)})." });
        }

        profile = Current(profile);
        if (request.Page is { } number && (number < 1 || number > profile.Pages.Count))
            return Invalid(new List<string> { $"page {number} does not exist (the profile has {profile.Pages.Count} page(s), numbered from 1)." });

        var pages = request.Page is { } one ? new List<KeyPageModel> { profile.Pages[one - 1] } : profile.Pages;
        if (request.Kind == null && preset == null) pages = pages.Where(p => p.WallpaperMode == DeckWallpaperMode.Scene).ToList();
        if (pages.Count == 0)
        {
            return request.Clear
                ? (200, new SceneResult(0))
                : Invalid(new List<string> { "no scene is shown there: give 'kind' or 'preset' to put one on." });
        }

        _profiles.Backups.CreateSnapshot("before-replace");
        foreach (var page in pages)
        {
            if (request.Clear)
            {
                page.Scene = null;
                page.WallpaperMode = string.IsNullOrWhiteSpace(page.PanoramicWallpaperPath) ? DeckWallpaperMode.PerKey : DeckWallpaperMode.PanoramicDeck;
            }
            else
            {
                page.Scene = request.ApplyTo(page.WallpaperMode == DeckWallpaperMode.Scene ? page.Scene : null, preset?.Scene);
                page.WallpaperMode = DeckWallpaperMode.Scene;
            }
        }

        // the profile keeps the look of page 1 twice, like its keys
        if (pages.Contains(profile.Pages[0]))
        {
            profile.WallpaperMode = profile.Pages[0].WallpaperMode;
            profile.Scene = profile.Pages[0].Scene?.Clone();
        }

        _profiles.SaveProfile(profile);
        Host?.ProfileChanged(profile.Id);
        return (200, new SceneResult(pages.Count));
    }
}
