using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MasterHub.Core.Actions;
using MasterHub.Core.Apps;
using MasterHub.Core.Profiles;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Api;

/// <summary>Routes that build up a configuration (T-26): a new profile, pages, and what is installed to put on keys.</summary>
public sealed partial class LocalApiServer
{
    private const int MaxPages = 20;
    private const int MaxNameLength = 40;

    /// <summary>The installed programs and games (T-36). Without it <c>GET /api/apps</c> answers 503.</summary>
    public IInstalledAppsService? Apps { get; set; }

    private static (string? Name, string? Error) ReadName(string? body)
    {
        NameRequest? request;
        try { request = body == null ? null : JsonSerializer.Deserialize<NameRequest>(body, ApiJson.Options); }
        catch (JsonException) { return (null, "invalid JSON"); }

        string name = (request?.Name ?? "").Trim();
        if (name.Length > MaxNameLength) return (null, $"a name has {MaxNameLength} characters at most");
        return (name, null);
    }

    private (int Status, object? Payload) PostProfile(string? body)
    {
        var (name, error) = ReadName(body);
        if (error != null) return (422, new { error });
        if (name!.Length == 0) return (422, new { error = "a profile needs a name" });
        if (_profiles.GetAllProfiles().Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return (409, new { error = $"a profile called \"{name}\" exists already" });

        var profile = _profiles.CreateProfile(name, setAsActive: false);
        Host?.ProfileChanged(profile.Id);
        return (200, new CreatedProfile(profile.Id, profile.Name));
    }

    /// <summary>The profile as the Studio has it now, ready to change its pages.</summary>
    private ProfileModel Current(ProfileModel profile)
    {
        Host?.FlushActiveProfile();
        profile = _profiles.GetAllProfiles().FirstOrDefault(p => p.Id == profile.Id) ?? profile;
        if (profile.Pages == null || profile.Pages.Count == 0)
            profile.Pages = new List<KeyPageModel> { new() { PageIndex = 0, Name = DefaultNames.Page(1), Keys = new List<KeyAssignmentModel>(profile.Keys) } };
        return profile;
    }

    private (int Status, object? Payload) PostPage(ProfileModel profile, string? body)
    {
        var (name, error) = ReadName(body);
        if (error != null) return (422, new { error });

        profile = Current(profile);
        if (profile.Pages.Count >= MaxPages) return (409, new { error = $"a profile has {MaxPages} pages at most here" });

        _profiles.Backups.CreateSnapshot("before-replace");
        int index = profile.Pages.Count;
        profile.Pages.Add(KeyPageModel.Create(index, name!.Length == 0 ? null : name));
        _profiles.SaveProfile(profile);
        Host?.ProfileChanged(profile.Id);
        return (200, new PageResult(index + 1, profile.Pages.Count));
    }

    private (int Status, object? Payload) DeletePage(ProfileModel profile, string number, AssistantLimits? assistant)
    {
        profile = Current(profile);
        if (!int.TryParse(number, out int page) || page < 1 || page > profile.Pages.Count)
            return (404, new { error = $"the profile has pages 1 … {profile.Pages.Count}" });
        if (page == 1) return (409, new { error = "the first page cannot be removed" });

        // an assistant never throws away what somebody built: only an empty page, unless "more power" is on
        if (assistant is { MorePower: false } && profile.Pages[page - 1].Keys.Any(IsUsed))
            return (422, new { error = "this page has keys on it – clear them first (clear_control), or ask the user to delete the page" });

        _profiles.Backups.CreateSnapshot("before-replace");
        profile.Pages.RemoveAt(page - 1);
        for (int i = 0; i < profile.Pages.Count; i++)
        {
            profile.Pages[i].PageIndex = i;
            profile.Pages[i].Name = DefaultNames.Renumbered(profile.Pages[i].Name, i + 1);
        }
        _profiles.SaveProfile(profile);
        Host?.ProfileChanged(profile.Id);
        return (200, new PageResult(page, profile.Pages.Count));
    }

    private static bool IsUsed(KeyAssignmentModel key) =>
        key.Action is not (DeckActionType.None or DeckActionType.DefaultNumber or DeckActionType.GoBack) ||
        key.Gestures != null || !string.IsNullOrEmpty(key.CustomTitle) || !string.IsNullOrEmpty(key.ImagePath);

    private (int Status, object? Payload) GetApps()
    {
        if (Apps == null) return (503, new { error = "the list of installed programs is not available" });

        // the first question after a start may come before anything was scanned
        if (Apps.Apps.Count == 0) Apps.RefreshAsync().Wait(TimeSpan.FromSeconds(20));

        return (200, new ApiApps(Apps.Apps.Select(a => new ApiApp(a.Name, a.Kind.ToString(), a.IsGame, a.LaunchTarget)).ToList()));
    }
}
