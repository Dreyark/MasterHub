using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Integrations;

/// <summary>What a field asks for, when a connected program knows the names that fit.</summary>
public enum NameKind
{
    None = 0,
    HomeAssistantEntity,
    HomeAssistantToggle,
    HomeAssistantTurnOn,
    HomeAssistantTurnOff,
    HomeAssistantLevel,
    ObsScene,
    ObsAudio,
    ObsSource,
    ObsSceneCollection,
    ObsProfile,
    ObsFilter,
    StreamlabsScene,
    StreamlabsSource,
    StreamlabsAudio,
    SpotifyPlaylist,
    SpotifyPlaylistLink,
    DiscordVoiceChannel
}

/// <param name="Value">What the profile keeps, e.g. <c>light.desk</c>.</param>
/// <param name="Title">What a person calls it.</param>
/// <param name="Detail">What tells two of the same name apart: the id, the scene, the server.</param>
public sealed record NameChoice(string Value, string Title, string Detail = "");

public static class NameKinds
{
    /// <summary>The kind of name that a key action, a turn job or the target of a fader asks for.</summary>
    public static NameKind Of(object? job) => job switch
    {
        DeckActionType.HomeAssistantToggle => NameKind.HomeAssistantToggle,
        DeckActionType.HomeAssistantTurnOn => NameKind.HomeAssistantTurnOn,
        DeckActionType.HomeAssistantTurnOff => NameKind.HomeAssistantTurnOff,
        DeckActionType.ObsSceneSwitch => NameKind.ObsScene,
        DeckActionType.ObsSourceMute => NameKind.ObsAudio,
        DeckActionType.ObsSourceVisibility => NameKind.ObsSource,
        DeckActionType.ObsSceneCollection => NameKind.ObsSceneCollection,
        DeckActionType.ObsProfile => NameKind.ObsProfile,
        DeckActionType.ObsFilterToggle => NameKind.ObsFilter,
        DeckActionType.StreamlabsSceneSwitch => NameKind.StreamlabsScene,
        DeckActionType.StreamlabsSourceToggle => NameKind.StreamlabsSource,
        DeckActionType.StreamlabsMuteToggle => NameKind.StreamlabsAudio,
        DeckActionType.SpotifyPlaylistAdd or DeckActionType.SpotifyPlaylistRemove => NameKind.SpotifyPlaylist,
        DeckActionType.SpotifyPlayUri => NameKind.SpotifyPlaylistLink,
        DeckActionType.DiscordJoinVoiceChannel => NameKind.DiscordVoiceChannel,
        RollerActionType.ObsSourceVolume or AudioTargetType.ObsSource => NameKind.ObsAudio,
        RollerActionType.StreamlabsSourceVolume or AudioTargetType.StreamlabsSource => NameKind.StreamlabsAudio,
        RollerActionType.HomeAssistantLightBrightness or AudioTargetType.HomeAssistantLight => NameKind.HomeAssistantLevel,
        _ => NameKind.None
    };

    /// <summary>The program that knows the names. A product name, the same in every language.</summary>
    public static string ProgramOf(NameKind kind) => kind switch
    {
        NameKind.None => "",
        >= NameKind.HomeAssistantEntity and <= NameKind.HomeAssistantLevel => "Home Assistant",
        >= NameKind.ObsScene and <= NameKind.ObsFilter => "OBS Studio",
        >= NameKind.StreamlabsScene and <= NameKind.StreamlabsAudio => "Streamlabs Desktop",
        NameKind.SpotifyPlaylist or NameKind.SpotifyPlaylistLink => "Spotify",
        _ => "Discord"
    };
}

public interface INameLists
{
    /// <summary>The names to choose from, sorted; <c>null</c> when the program is not connected or did not answer.</summary>
    Task<IReadOnlyList<NameChoice>?> ReadAsync(NameKind kind, CancellationToken ct = default);
}

/// <summary>Asks the connected programs for names, so that nobody has to copy a scene, a source or an entity id by hand. Reads only.</summary>
public sealed class NameLists(IHomeAssistantService home, IObsService obs, IStreamlabsService streamlabs, ISpotifyService spotify,
    IDiscordService discord, IProfileService profiles) : INameLists
{
    /// <summary>What can be switched on and off. Sensors, people and the weather would only make the list longer.</summary>
    private static readonly HashSet<string> Switches = new(StringComparer.OrdinalIgnoreCase)
    {
        "light", "switch", "fan", "climate", "media_player", "input_boolean", "humidifier", "siren", "remote", "script", "automation"
    };

    public async Task<IReadOnlyList<NameChoice>?> ReadAsync(NameKind kind, CancellationToken ct = default)
    {
        var found = kind switch
        {
            NameKind.HomeAssistantEntity => await HomeAsync(_ => true, ct).ConfigureAwait(false),
            NameKind.HomeAssistantToggle => await HomeAsync(e => Switches.Contains(e.Domain) || e.Domain is "cover" or "valve" or "scene", ct).ConfigureAwait(false),
            NameKind.HomeAssistantTurnOn => await HomeAsync(e => Switches.Contains(e.Domain) || e.Domain is "scene" or "water_heater", ct).ConfigureAwait(false),
            NameKind.HomeAssistantTurnOff => await HomeAsync(e => Switches.Contains(e.Domain) || e.Domain is "water_heater", ct).ConfigureAwait(false),
            NameKind.HomeAssistantLevel => await HomeAsync(e => HomeAssistantLevels.Supports(e.EntityId), ct).ConfigureAwait(false),
            >= NameKind.ObsScene and <= NameKind.ObsFilter => await ObsAsync(kind, ct).ConfigureAwait(false),
            >= NameKind.StreamlabsScene and <= NameKind.StreamlabsAudio => await StreamlabsAsync(kind, ct).ConfigureAwait(false),
            NameKind.SpotifyPlaylist or NameKind.SpotifyPlaylistLink => await PlaylistsAsync(kind == NameKind.SpotifyPlaylistLink, ct).ConfigureAwait(false),
            NameKind.DiscordVoiceChannel => (await discord.GetVoiceChannelsAsync(ct).ConfigureAwait(false))?.Select(c => new NameChoice(c.Id, c.Name, c.Server)),
            _ => null
        };

        return found?.DistinctBy(c => c.Value).OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.Detail, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<NameChoice>? Plain(IEnumerable<string>? names) => names?.Select(n => new NameChoice(n, n));

    private async Task<IEnumerable<NameChoice>?> HomeAsync(Func<HomeAssistantEntityModel, bool> fits, CancellationToken ct)
    {
        if (!home.IsConnected) return null;

        var entities = home.Entities;
        if (entities.Count == 0) entities = await home.FetchEntitiesAsync(ct).ConfigureAwait(false);   // just connected
        return entities.Where(fits).Select(e => new NameChoice(e.EntityId, e.FriendlyName, e.EntityId));
    }

    private async Task<IEnumerable<NameChoice>?> ObsAsync(NameKind kind, CancellationToken ct)
    {
        if (!obs.IsConnected)
        {
            var settings = profiles.GetObsSettings();
            await obs.ConnectAsync(settings.Host, settings.Port, settings.Password, ct).ConfigureAwait(false);
            if (!obs.IsConnected) return null;
        }

        return kind switch
        {
            NameKind.ObsScene => Plain(await obs.GetSceneNamesAsync(ct).ConfigureAwait(false)),
            NameKind.ObsAudio => Plain(await obs.GetAudioInputNamesAsync(ct).ConfigureAwait(false)),
            NameKind.ObsSceneCollection => Plain(await obs.GetSceneCollectionNamesAsync(ct).ConfigureAwait(false)),
            NameKind.ObsProfile => Plain(await obs.GetProfileNamesAsync(ct).ConfigureAwait(false)),
            NameKind.ObsSource => (await obs.GetSceneSourcesAsync(ct).ConfigureAwait(false))?
                .GroupBy(s => s.Source).Select(g => new NameChoice(g.Key, g.Key, string.Join(", ", g.Select(s => s.Scene).Distinct()))),
            _ => (await obs.GetFilterNamesAsync(ct).ConfigureAwait(false))?
                .Select(f => new NameChoice($"{f.Source}|{f.Filter}", f.Filter, f.Source))
        };
    }

    private async Task<IEnumerable<NameChoice>?> StreamlabsAsync(NameKind kind, CancellationToken ct)
    {
        var settings = profiles.GetStreamlabsSettings();
        if (!await streamlabs.EnsureConnectedAsync(settings.Host, settings.Port, settings.ApiToken, ct).ConfigureAwait(false)) return null;

        return kind switch
        {
            NameKind.StreamlabsScene => (await streamlabs.GetScenesAsync(ct).ConfigureAwait(false)).Select(s => new NameChoice(s.Name, s.Name)),
            NameKind.StreamlabsAudio => Plain(await streamlabs.GetAudioSourceNamesAsync(ct).ConfigureAwait(false)),
            _ => (await streamlabs.GetSceneSourcesAsync(ct).ConfigureAwait(false))?
                .GroupBy(s => s.Source).Select(g => new NameChoice(g.Key, g.Key, string.Join(", ", g.Select(s => s.Scene).Distinct())))
        };
    }

    /// <param name="links">The field takes only a link. The other fields take a name too, which reads better, unless two playlists share it.</param>
    private async Task<IEnumerable<NameChoice>?> PlaylistsAsync(bool links, CancellationToken ct)
    {
        if (!spotify.IsConnected) return null;

        var lists = await spotify.GetUserPlaylistsAsync(ct).ConfigureAwait(false);
        return lists.Select(p => new NameChoice(links || !IsClear(p.Name) ? p.Uri : p.Name, p.Name));

        bool IsClear(string name) => !name.Contains(':') &&
            lists.Count(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase)) == 1;
    }
}
