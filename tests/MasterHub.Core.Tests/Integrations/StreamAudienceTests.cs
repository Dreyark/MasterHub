using System.Net;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The number of viewers on Twitch, Kick and YouTube, and as a live value.</summary>
public sealed class StreamAudienceTests
{
    private sealed class Stored(string token) : IKickTokenSource
    {
        public string Current => token;

        public Task<string?> RefreshAsync(string stale, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("", "user_id=1111")]
    [InlineData(" @Streamer ", "user_login=streamer")]
    public async Task Twitch_CountsTheViewers_OfYourOwnOrAnotherChannel(string channel, string asked)
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.OK, "{\"data\":[{\"viewer_count\":1234}]}"));
        using var twitch = new TwitchService(new HttpClient(handler));
        twitch.SetHelixCredentials("client-1", "1111", "tok");

        Assert.Equal(new StreamAudience(true, 1234), await twitch.GetAudienceAsync(channel));
        Assert.Equal("https://api.twitch.tv/helix/streams?" + asked, Assert.Single(handler.Requests).Url);
    }

    [Fact]
    public async Task Twitch_TellsOffline_FromNoAnswer()
    {
        var (status, body) = (HttpStatusCode.OK, "{\"data\":[]}");
        var handler = new RecordingHandler(_ => (status, body));
        using var twitch = new TwitchService(new HttpClient(handler));
        Assert.Null(await twitch.GetAudienceAsync("x"));   // not signed in
        Assert.Empty(handler.Requests);

        twitch.SetHelixCredentials("client-1", "1111", "tok");
        Assert.Equal(new StreamAudience(false, 0), await twitch.GetAudienceAsync("x"));
        status = HttpStatusCode.Unauthorized;
        Assert.Null(await twitch.GetAudienceAsync("x"));
    }

    [Theory]
    [InlineData("", "https://api.kick.com/public/v1/channels")]
    [InlineData("@John-Doe", "https://api.kick.com/public/v1/channels?slug=john-doe")]
    public async Task Kick_CountsTheViewers(string channel, string asked)
    {
        string body = "{\"data\":[{\"stream\":{\"is_live\":true,\"viewer_count\":67}}]}";
        var handler = new RecordingHandler(_ => (HttpStatusCode.OK, body));
        using var kick = new KickService(new HttpClient(handler), new Stored("tok"));

        Assert.Equal(new StreamAudience(true, 67), await kick.GetAudienceAsync(channel));
        Assert.Equal(asked, handler.Requests[0].Url);

        body = "{\"data\":[{\"stream\":{\"is_live\":false,\"viewer_count\":67}}]}";
        Assert.Equal(new StreamAudience(false, 0), await kick.GetAudienceAsync(channel));
        body = "{\"data\":[]}";   // no such channel
        Assert.Null(await kick.GetAudienceAsync(channel));

        using var nobody = new KickService(new HttpClient(handler), new Stored(""));
        Assert.Null(await nobody.GetAudienceAsync(channel));
    }

    [Fact]
    public async Task YouTube_LeavesTheStateOfItsOwnKeysAlone()
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.OK, "\"isLive\":true,\"concurrentViewers\":\"88\""));
        using var youTube = new YouTubeService(handler);
        int told = 0;
        youTube.StatusUpdated += _ => told++;

        Assert.Equal(new StreamAudience(true, 88), await youTube.GetAudienceAsync("@somebody"));

        Assert.Equal("https://www.youtube.com/@somebody/live", Assert.Single(handler.Requests).Url);
        Assert.False(youTube.IsLive);
        Assert.Equal(0, told);
        Assert.Null(await youTube.GetAudienceAsync(" "));   // no channel in the settings either
        youTube.Configure("@mine");
        Assert.NotNull(await youTube.GetAudienceAsync(" "));
        Assert.Equal("https://www.youtube.com/@mine/live", handler.Requests[^1].Url);
    }

    /// <summary>The pieces of a live page as YouTube served it on 2026-12-25.</summary>
    [Theory]
    [InlineData("\"viewCount\":\"5937438\",\"isLiveNow\":true,\"isLive\":true,\"originalViewCount\":\"7691\"", true, 7691)]
    [InlineData("\"viewCount\":\"1849527958\",\"originalViewCount\":\"1849527958\"", false, 0)]
    public async Task YouTube_DoesNotTakeAllViewsForViewers(string page, bool live, int viewers)
    {
        using var youTube = new YouTubeService(new RecordingHandler(_ => (HttpStatusCode.OK, page)));
        Assert.Equal(new StreamAudience(live, viewers), await youTube.GetAudienceAsync("@ann"));
        Assert.Equal(viewers, (await youTube.FetchStreamStatusAsync("@ann")).ConcurrentViewers);
    }

    /// <summary>Where the redirects of YouTube end for a new visitor from the EU.</summary>
    private sealed class ConsentWall : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>consent</html>"),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://consent.youtube.com/ml?continue=x")
            });
    }

    [Fact]
    public async Task YouTube_TheConsentPage_IsNotAStreamThatEnded()
    {
        using var youTube = new YouTubeService(new ConsentWall());
        Assert.Null(await youTube.GetAudienceAsync("@ann"));
        Assert.False((await youTube.FetchStreamStatusAsync("@ann")).Success);
    }

    [Fact]
    public async Task YouTube_WithAHiddenNumber_SaysNothing_InsteadOfZero()
    {
        using var youTube = new YouTubeService(new RecordingHandler(_ => (HttpStatusCode.OK, "\"viewCount\":\"5937438\",\"isLive\":true")));
        Assert.Null(await youTube.GetAudienceAsync("@ann"));
    }

    [Fact]
    public async Task AsALiveValue_LimitsHoldOnlyWhileTheStreamIsLive()
    {
        StreamAudience? audience = new(true, 250);
        var asked = new List<string>();
        var clock = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        using var service = new LiveValueService(now: () => clock, audience: (source, channel, _) => { asked.Add($"{source}:{channel}"); return Task.FromResult<StreamAudience?>(audience); });
        var mine = new LiveValueSettings { Kind = LiveValueSourceKind.TwitchViewers, RefreshSeconds = 5, WarnAt = 10, AlertAt = 5, Worse = WorseWhen.Lower, Maximum = 500 };
        var other = new LiveValueSettings { Kind = LiveValueSourceKind.TwitchViewers, Channel = " ann " };
        service.SetDemand([mine, other]);

        await service.TickAsync();
        var shown = LiveValueFormatter.Render(service.GetReading(mine), mine);
        Assert.Equal(("250", LiveSeverity.Normal, 0.5), (shown.Text, shown.Severity, shown.Percent));
        Assert.Equal(["TwitchViewers:", "TwitchViewers:ann"], asked.Order());

        clock += TimeSpan.FromSeconds(20);
        await service.TickAsync();
        Assert.Equal(2, asked.Count);   // not more often than every 30 s

        clock += TimeSpan.FromSeconds(11);
        audience = new(false, 0);
        await service.TickAsync();
        shown = LiveValueFormatter.Render(service.GetReading(mine), mine);
        Assert.Equal(("– " + LocalizationService.Instance.GetString("Live_Offline", ""), LiveSeverity.Normal, null), (shown.Text, shown.Severity, shown.Percent));

        clock += TimeSpan.FromSeconds(31);
        audience = null;
        await service.TickAsync();
        Assert.Equal(LiveReadingState.Error, service.GetReading(mine).State);
    }

    [Fact]
    public void NoChannel_MeansYourOwn()
    {
        Assert.True(new LiveValueSettings { Kind = LiveValueSourceKind.YouTubeViewers }.IsConfigured);
        Assert.True(new LiveValueSettings { Kind = LiveValueSourceKind.KickViewers }.IsConfigured);
        Assert.Equal(60, new LiveValueSettings { Kind = LiveValueSourceKind.YouTubeViewers, RefreshSeconds = 5 }.EffectiveRefreshSeconds);
    }
}
