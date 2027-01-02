using System.Net;
using System.Text.Json;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>Raids and ads through Helix, with answers in the shape of the Twitch reference; nothing is sent to Twitch.</summary>
public class TwitchRaidAndAdTests
{
    private DateTimeOffset _now = new(2026, 12, 27, 20, 0, 0, TimeSpan.Zero);

    private TwitchService Twitch(RecordingHandler handler)
    {
        var twitch = new TwitchService(new HttpClient(handler)) { Now = () => _now };
        twitch.SetHelixCredentials("client-1", "1111", "oauth:tok");
        return twitch;
    }

    private static (HttpStatusCode, string) User(string id) => (HttpStatusCode.OK, $$"""{"data":[{"id":"{{id}}"}]}""");

    [Fact]
    public async Task ARaid_WaitsNinetySeconds_AndCanBeTakenBack()
    {
        var handler = new RecordingHandler(r => r.Url.Contains("/users?") ? User("2222") : r.Method == HttpMethod.Post
            ? (HttpStatusCode.OK, """{"data":[{"created_at":"2026-12-27T20:00:00Z","is_mature":false}]}""") : (HttpStatusCode.NoContent, ""));
        using var twitch = Twitch(handler);

        Assert.True((await twitch.StartRaidAsync(" @Ann ")).Success);

        Assert.Equal("https://api.twitch.tv/helix/users?login=ann", handler.Requests[0].Url);
        Assert.Equal("https://api.twitch.tv/helix/raids?from_broadcaster_id=1111&to_broadcaster_id=2222", handler.Requests[1].Url);
        Assert.Equal(("ann", 90), (twitch.LastRaidTargetChannel, twitch.Raid!.SecondsLeft(_now)));
        _now += TimeSpan.FromSeconds(30.5);
        Assert.Equal(60, twitch.Raid!.SecondsLeft(_now));

        Assert.False((await twitch.CancelRaidAsync()).IsFailure);
        Assert.Equal(("DELETE", "https://api.twitch.tv/helix/raids?broadcaster_id=1111"), (handler.Requests[2].Method.Method, handler.Requests[2].Url));
        Assert.Null(twitch.Raid);

        await twitch.StartRaidAsync("ann");
        _now += TimeSpan.FromSeconds(90);
        Assert.Null(twitch.Raid);   // it went
    }

    [Fact]
    public async Task ARaidThatHasGone_CannotBeCancelled_AndTheCountdownEnds()
    {
        var handler = new RecordingHandler(r => r.Url.Contains("/users?") ? User("2222") : r.Method == HttpMethod.Post
            ? (HttpStatusCode.OK, "{}") : (HttpStatusCode.NotFound, """{"message":"none"}"""));
        using var twitch = Twitch(handler);
        await twitch.StartRaidAsync("ann");

        Assert.Equal(ServiceText.Of("RaidNothingToCancel"), (await twitch.CancelRaidAsync()).Reason);
        Assert.Null(twitch.Raid);
    }

    [Theory]
    [InlineData("", "RaidNoTarget")]
    [InlineData("nobody", "RaidNoChannel")]
    [InlineData("me", "RaidSelf")]
    public async Task ARaidThatCannotBe_SaysWhy(string target, string reason)
    {
        var handler = new RecordingHandler(r => r.Url.EndsWith("login=me") ? User("1111") : (HttpStatusCode.OK, """{"data":[]}"""));
        using var twitch = Twitch(handler);
        var result = await twitch.StartRaidAsync(target);
        Assert.Equal((false, ServiceText.Of(reason, target)), (result.Success, result.ErrorMessage));
        Assert.Null(twitch.Raid);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ARefusal_IsAFailure_EvenWhileTheChatIsConnected()
    {
        // it used to send "/raid", "/unraid" and "/commercial" to the chat then, which does nothing, and to report success
        var handler = new RecordingHandler(r => r.Url.Contains("/users?") ? User("2222") : (HttpStatusCode.Unauthorized, """{"message":"Missing scope: x"}"""));
        using var twitch = Twitch(handler);
        typeof(TwitchService).GetField("_isConnected", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(twitch, true);

        var raid = await twitch.StartRaidAsync("ann");
        var ad = await twitch.StartCommercialAsync(60);

        Assert.False(raid.Success || ad.Success);
        Assert.Contains("Missing scope", raid.ErrorMessage);
        Assert.Contains("Missing scope", ad.ErrorMessage);
        Assert.Contains("Missing scope", (await twitch.CancelRaidAsync()).Reason);
        Assert.Equal((null, null), (twitch.Raid, twitch.Ad));
    }

    [Theory]
    [InlineData(-5, 30)]
    [InlineData(31, 60)]
    [InlineData(90, 90)]
    [InlineData(int.MaxValue, 180)]
    public async Task AnAd_RunsForAsLongAsTwitchSays(int asked, int sent)
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.OK, """{"data":[{"length":25,"message":"","retry_after":480}]}"""));
        using var twitch = Twitch(handler);

        var result = await twitch.StartCommercialAsync(asked);

        Assert.Equal((true, 25, 480), (result.Success, result.LengthSeconds, result.RetryAfterSeconds));
        Assert.Equal(sent, JsonDocument.Parse(handler.Requests.Single().Body).RootElement.GetProperty("length").GetInt32());
        Assert.Equal(25, twitch.Ad!.SecondsLeft(_now));
        _now += TimeSpan.FromSeconds(25);
        Assert.Null(twitch.Ad);
    }

    [Fact]
    public void AClockThatWasSetBack_NeverShowsMoreThanThereWas() =>
        Assert.Equal(30, new StreamCountdown(_now.AddSeconds(30), 30).SecondsLeft(_now.AddHours(-1)));
}
