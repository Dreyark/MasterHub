using System.Net;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;
using MasterHub.Core.SystemControl;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The Spotify client with answers of our own; nothing goes to Spotify.</summary>
public sealed class SpotifyClientTests : IDisposable
{
    private const string Player = """
        {"is_playing":true,"shuffle_state":true,"repeat_state":"context","progress_ms":1000,"device":{"volume_percent":35},
         "item":{"id":"t1","name":"Song","duration_ms":200000,"artists":[{"name":"Band"}],"album":{"name":"Album","images":[{"url":"https://i.example/a.jpg"}]}}}
        """;

    private readonly RecordingHandler _http;
    private readonly SpotifyService _spotify;
    private readonly SpotifySettingsModel _settings = new()
    {
        ClientId = "client", AccessToken = "old", RefreshToken = "refresh-1", TokenExpiresAtUtc = DateTime.UtcNow.AddHours(1),
        AutoConnect = false, FallbackToDesktopHotkeys = false
    };
    private readonly Stub<IProfileService> _profiles;
    private readonly Stub<ISystemControlService> _windows;
    private Func<RecordingHandler.Captured, (HttpStatusCode, string)> _answer;

    public SpotifyClientTests()
    {
        _answer = request =>
            request.Url.Contains("/api/token") ? (HttpStatusCode.OK, """{"access_token":"new","refresh_token":"refresh-2","expires_in":3600}""")
            : request.Url.EndsWith("/me/player") ? (HttpStatusCode.OK, Player)
            : request.Url.Contains("/me/library/contains?uris=spotify%3Atrack%3At1") ? (HttpStatusCode.OK, "[true]")
            : (HttpStatusCode.NoContent, "");
        _http = new RecordingHandler(request => _answer(request));
        (var profiles, _profiles) = Stub<IProfileService>.New();
        (var system, _windows) = Stub<ISystemControlService>.New();
        _spotify = new SpotifyService(profiles, system, _http);
        _spotify.Configure(_settings);
    }

    public void Dispose() => _spotify.Dispose();

    [Fact]
    public async Task WhatPlays_IsReadWhole()
    {
        var state = await _spotify.RefreshPlaybackStateAsync();

        Assert.Equal(("Song", "Band", "Album", 35), (state!.TrackTitle, state.ArtistName, state.AlbumTitle, state.VolumePercent));
        Assert.True(state.IsPlaying && state.IsShuffle && state.IsLiked);
        Assert.Equal(SpotifyRepeatMode.Context, state.RepeatMode);
        Assert.All(_http.Requests, r => Assert.Equal("Bearer old", r.Headers["Authorization"]));
    }

    [Fact]
    public async Task ADeviceWithoutAVolume_StillShowsWhatPlays()
    {
        _answer = r => (HttpStatusCode.OK, r.Url.EndsWith("/me/player") ? Player.Replace("35", "null") : "[false]");

        await _spotify.RefreshPlaybackStateAsync();

        Assert.Equal("Song", _spotify.CurrentTrackTitle);
        Assert.Equal(100, _spotify.VolumePercent);
    }

    [Fact]
    public async Task AnOldToken_IsRenewedAndSaved_BeforeTheRequest()
    {
        _settings.TokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5);

        Assert.True(await _spotify.NextTrackAsync());

        Assert.Equal("https://accounts.spotify.com/api/token", _http.Requests[0].Url);
        Assert.Contains("refresh_token=refresh-1", _http.Requests[0].Body);
        Assert.Equal("Bearer new", _http.Requests[1].Headers["Authorization"]);
        Assert.Equal("refresh-2", _settings.RefreshToken);
        Assert.Contains(_profiles.Calls, c => c.Name == "SaveSpotifySettings");
    }

    [Fact]
    public async Task ATokenThatSpotifyNoLongerTakes_IsRenewedTheNextTime()
    {
        var normal = _answer;
        _answer = r => r.Headers.GetValueOrDefault("Authorization") == "Bearer old" ? (HttpStatusCode.Unauthorized, "{}") : normal(r);

        await _spotify.RefreshPlaybackStateAsync();
        Assert.Null(_spotify.CurrentTrackTitle);
        await _spotify.RefreshPlaybackStateAsync();
        Assert.Equal("Song", _spotify.CurrentTrackTitle);
    }

    [Fact]
    public async Task TooManyRequests_IsRespected()
    {
        _answer = _ => (HttpStatusCode.TooManyRequests, "");
        await _spotify.RefreshPlaybackStateAsync();
        await _spotify.RefreshPlaybackStateAsync();
        Assert.Single(_http.Requests);
    }

    private string[] VolumesSent => [.. _http.Requests.Where(r => r.Url.Contains("/me/player/volume")).Select(r => $"{r.Method} {r.Url[(r.Url.IndexOf('?') + 1)..]}")];

    [Fact]
    public async Task TheVolume_IsSteppedFromWhereItIs_AndAnOldReportDoesNotTakeItBack()
    {
        var (result, percent) = await _spotify.StepVolumeAsync(10);
        Assert.Equal((false, 45), (result.IsFailure, percent));

        await _spotify.RefreshPlaybackStateAsync();   // Spotify still says 35
        (_, percent) = await _spotify.StepVolumeAsync(-5);

        Assert.Equal(40, percent);
        Assert.Equal(["PUT volume_percent=45", "PUT volume_percent=40"], VolumesSent);
        Assert.False((await _spotify.SetVolumeAsync(140)).IsFailure);
        Assert.Equal("PUT volume_percent=100", VolumesSent[^1]);
    }

    [Theory]
    [InlineData("\"volume_percent\":null")]
    [InlineData("\"volume_percent\":35,\"supports_volume\":false")]
    public async Task ADeviceThatKeepsItsVolume_IsNotAsked(string device)
    {
        _answer = r => (HttpStatusCode.OK, r.Url.EndsWith("/me/player") ? Player.Replace("\"volume_percent\":35", device) : "[false]");

        var (result, _) = await _spotify.StepVolumeAsync(10);

        Assert.Equal(ServiceText.Of("SpotifyVolume"), result.Reason);
        Assert.Empty(VolumesSent);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "SpotifyVolume")]
    [InlineData(HttpStatusCode.NotFound, "SpotifyNothingPlays")]
    [InlineData(HttpStatusCode.InternalServerError, "ServiceRefused")]
    public async Task AVolumeSpotifyRefuses_SaysWhy(HttpStatusCode status, string reason)
    {
        _answer = _ => (status, "{}");
        Assert.Equal(ServiceText.Of(reason), (await _spotify.SetVolumeAsync(20)).Reason);
        Assert.Equal(100, _spotify.VolumePercent);
    }

    [Fact]
    public async Task WithoutPremium_TheMediaKeysOfWindowsHelp_AndWhatTheyCannotDoIsNotASuccess()
    {
        await _spotify.RefreshPlaybackStateAsync();
        _answer = _ => (HttpStatusCode.Forbidden, "{}");   // no Premium

        Assert.True(await _spotify.PlayPauseAsync());
        Assert.True(await _spotify.NextTrackAsync());
        Assert.Equal(new[] { "PlayPause", "NextTrack" }, _windows.Calls.Select(c => c.Name));

        Assert.False(await _spotify.ToggleShuffleAsync());
        Assert.False(await _spotify.AddToQueueAsync("spotify:track:abc"));
        Assert.True(_spotify.IsShuffle);
    }

    [Fact]
    public async Task Like_UsesTheLibraryAddresses_AndAsksWhatPlaysFirst()
    {
        // the old addresses (/me/tracks) are gone for personal apps since February 2026
        Assert.True(await _spotify.ToggleLikeTrackAsync());   // t1 is liked already, so this takes the like back
        Assert.Equal((HttpMethod.Delete, "https://api.spotify.com/v1/me/library?uris=spotify%3Atrack%3At1"), (_http.Requests[^1].Method, _http.Requests[^1].Url));
        Assert.True(await _spotify.ToggleLikeTrackAsync());
        Assert.Equal((HttpMethod.Put, "https://api.spotify.com/v1/me/library?uris=spotify%3Atrack%3At1"), (_http.Requests[^1].Method, _http.Requests[^1].Url));
        Assert.DoesNotContain(_http.Requests, r => r.Url.Contains("/me/tracks"));
    }

    [Theory]
    [InlineData("https://open.spotify.com/playlist/xyz?si=1")]
    [InlineData("spotify:playlist:xyz")]
    [InlineData(" evening ")]
    public async Task TheSongThatPlays_GoesOnAPlaylist_OnceAPress_AndOffIt(string playlist)
    {
        var normal = _answer;
        _answer = r => r.Url.Contains("/me/playlists") ? (HttpStatusCode.OK, """{"items":[{"id":"abc","name":"Morning","items":{"total":3}},{"id":"xyz","name":"Evening","uri":"spotify:playlist:xyz","tracks":{"total":7}}]}""")
            : r.Url.EndsWith("/items") ? (HttpStatusCode.Created, """{"snapshot_id":"s"}""") : normal(r);

        Assert.Equal(ActionResult.Ok, await _spotify.ChangePlaylistAsync(playlist, add: true));
        Assert.Equal(ActionResult.Ok, await _spotify.ChangePlaylistAsync(playlist, add: true));   // the same press again adds nothing
        var added = Assert.Single(_http.Requests, r => r.Url.EndsWith("/items"));
        Assert.Equal((HttpMethod.Post, "https://api.spotify.com/v1/playlists/xyz/items", """{"uris":["spotify:track:t1"]}"""), (added.Method, added.Url, added.Body));

        Assert.Equal(ActionResult.Ok, await _spotify.ChangePlaylistAsync(playlist, add: false));
        Assert.Equal((HttpMethod.Delete, """{"items":[{"uri":"spotify:track:t1"}]}"""), (_http.Requests[^1].Method, _http.Requests[^1].Body));
        Assert.Equal(ActionResult.Ok, await _spotify.ChangePlaylistAsync(playlist, add: true));
        Assert.Equal(3, _http.Requests.Count(r => r.Url.EndsWith("/items")));

        Assert.Equal(new[] { 3, 7 }, (await _spotify.GetUserPlaylistsAsync()).Select(p => p.TrackCount));   // the new and the old name of the count
    }

    [Fact]
    public async Task APlaylistThatCannotBeChanged_SaysWhy()
    {
        async Task Fails(string playlist, string message) =>
            Assert.Equal(ActionResult.Failed(ServiceText.Of(message, playlist)), await _spotify.ChangePlaylistAsync(playlist, add: true));

        await Fails("", "SpotifyNoPlaylist");
        await Fails("spotify:album:q", "SpotifyUnknownPlaylist");
        await Fails("https://example.com/playlist/xyz", "SpotifyUnknownPlaylist");
        await Fails("No such name", "SpotifyUnknownPlaylist");
        Assert.DoesNotContain(_http.Requests, r => r.Url.EndsWith("/items"));

        var normal = _answer;
        _answer = r => r.Url.EndsWith("/items") ? (HttpStatusCode.Forbidden, "{}") : normal(r);   // signed in before this action existed
        await Fails("spotify:playlist:xyz", "SpotifyPlaylistDenied");
        _answer = r => r.Url.EndsWith("/me/player") ? (HttpStatusCode.OK, """{"is_playing":false,"item":null}""") : normal(r);
        await Fails("spotify:playlist:xyz", "SpotifyNothingPlays");
        (_settings.AccessToken, _settings.RefreshToken) = ("", "");
        await Fails("spotify:playlist:xyz", "SpotifySignIn");
    }

    [Theory]
    [InlineData("https://open.spotify.com/track/abc?si=1", "spotify:track:abc")]
    [InlineData("https://open.spotify.com/intl-pl/track/abc", "spotify:track:abc")]
    [InlineData("https://open.spotify.com/playlist/xyz", "spotify:playlist:xyz")]
    [InlineData("spotify:album:q", "spotify:album:q")]
    public async Task ALink_BecomesTheAddressSpotifyKnows(string link, string expected)
    {
        Assert.Equal(expected, SpotifyService.NormalizeSpotifyUri(link));
        Assert.True(await _spotify.AddToQueueAsync(link));
        Assert.EndsWith("queue?uri=" + Uri.EscapeDataString(expected), _http.Requests[0].Url);
    }
}
