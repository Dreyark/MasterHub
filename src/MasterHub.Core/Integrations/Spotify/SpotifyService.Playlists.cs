using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Spotify;

/// <summary>
/// The song that plays goes on a playlist or off it. Addresses of the Web API as of December 2026: since February 2026 the songs of a
/// playlist are its <c>items</c>, and a personal app saves songs through <c>/me/library</c> with their full <c>spotify:</c> address.
/// </summary>
public partial class SpotifyService
{
    private const string PlaylistPrefix = "spotify:playlist:";

    /// <summary>What this app put on a playlist last, and when: a key pressed twice would put the song there twice.</summary>
    private (string Playlist, string Track, long At) _lastAdded;
    private const long SamePressMs = 30_000;   // later the song may have been taken off elsewhere, so it is added again

    private static string TrackUri(string trackId) => Uri.EscapeDataString("spotify:track:" + trackId);

    public async Task<ActionResult> ChangePlaylistAsync(string playlist, bool add, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(playlist)) return ActionResult.Failed(ServiceText.Of("SpotifyNoPlaylist"));
        if (!await EnsureAccessTokenAsync(ct)) return ActionResult.Failed(ServiceText.Of("SpotifySignIn"));

        await RefreshPlaybackStateAsync(ct);   // the last look may be from before the song changed
        if (CurrentTrackId is not { Length: > 0 } track) return ActionResult.Failed(ServiceText.Of("SpotifyNothingPlays"));
        if (await PlaylistIdAsync(playlist.Trim(), ct) is not { } id) return ActionResult.Failed(ServiceText.Of("SpotifyUnknownPlaylist", playlist.Trim()));
        if (add && _lastAdded.Playlist == id && _lastAdded.Track == track && Environment.TickCount64 - _lastAdded.At < SamePressMs) return ActionResult.Ok;

        try
        {
            string uri = "spotify:track:" + track;
            object body = add ? new { uris = new[] { uri } } : new { items = new[] { new { uri } } };
            using var request = new HttpRequestMessage(add ? HttpMethod.Post : HttpMethod.Delete, $"{ApiBaseUrl}/playlists/{Uri.EscapeDataString(id)}/items");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var answer = await _httpClient.SendAsync(request, ct);
            if (!answer.IsSuccessStatusCode)
            {
                return ActionResult.Failed(answer.StatusCode switch
                {
                    // a sign-in from before this action has no right to change playlists; nor has anyone on a playlist of somebody else
                    HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => ServiceText.Of("SpotifyPlaylistDenied"),
                    HttpStatusCode.NotFound => ServiceText.Of("SpotifyUnknownPlaylist", playlist.Trim()),
                    _ => ServiceText.Of("ServiceRefused")
                });
            }

            _lastAdded = add ? (id, track, Environment.TickCount64) : default;
            return ActionResult.Ok;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            AppLog.Ignored(ex);
            return ActionResult.Failed(ServiceText.Of("ServiceRefused"));
        }
    }

    /// <summary>The id in a link or address, or that of the user's playlist with this name.</summary>
    private async Task<string?> PlaylistIdAsync(string playlist, CancellationToken ct)
    {
        string uri = NormalizeSpotifyUri(playlist);
        if (uri.StartsWith(PlaylistPrefix, StringComparison.OrdinalIgnoreCase)) return uri[PlaylistPrefix.Length..] is { Length: > 0 } id ? id : null;
        if (uri.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase) || uri.Contains("://", StringComparison.Ordinal)) return null;   // an album, a song, another site

        return (await GetUserPlaylistsAsync(ct)).FirstOrDefault(p => string.Equals(p.Name.Trim(), playlist, StringComparison.CurrentCultureIgnoreCase))?.Id;
    }
}
