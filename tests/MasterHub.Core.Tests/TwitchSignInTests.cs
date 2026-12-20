using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using Xunit;

namespace MasterHub.Tests;

/// <summary>Signing in to Twitch with a code and keeping the sign-in alive, against a pretend Twitch.</summary>
public sealed class TwitchSignInTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_twitch_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class FakeTwitch : HttpMessageHandler
    {
        public readonly List<(string Url, string Auth, string Body)> Calls = new();
        public Func<string, string, string, (HttpStatusCode, string)> Answer = (_, _, _) => (HttpStatusCode.OK, "{}");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            string auth = request.Headers.Authorization?.ToString() ?? "";
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((url, auth, body));
            var (status, json) = Answer(url, auth, body);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static TwitchDeviceAuth Auth(FakeTwitch twitch) => new(new HttpClient(twitch), (_, _) => Task.CompletedTask);

    private static (HttpStatusCode, string) Pair(string access, string refresh) =>
        (HttpStatusCode.OK, $"{{\"access_token\":\"{access}\",\"refresh_token\":\"{refresh}\",\"expires_in\":14000}}");

    private static (HttpStatusCode, string) No(string message) => (HttpStatusCode.BadRequest, $"{{\"status\":400,\"message\":\"{message}\"}}");

    private ProfileService Profiles(string token = "old", string? refresh = "renew-1")
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        profiles.SaveTwitchSettings(new TwitchSettingsModel { Channel = "me", ClientId = "cid", OAuthToken = token, RefreshToken = refresh });
        return profiles;
    }

    [Fact]
    public async Task TheCode_IsAskedFor_AndWaitedOn_UntilItIsTypedIn()
    {
        int polls = 0;
        var twitch = new FakeTwitch();
        twitch.Answer = (url, _, _) => url.EndsWith("/device")
            ? (HttpStatusCode.OK, "{\"device_code\":\"dev\",\"user_code\":\"ABCD-EFGH\",\"verification_uri\":\"https://www.twitch.tv/activate\",\"expires_in\":1800,\"interval\":5}")
            : ++polls < 3 ? No("authorization_pending") : Pair("a1", "r1");
        var auth = Auth(twitch);

        var code = await auth.StartAsync(" cid ");
        var tokens = await auth.WaitAsync("cid", code!);

        Assert.Equal("ABCD-EFGH", code!.UserCode);
        Assert.Equal(new TwitchTokens("a1", "r1"), tokens);
        Assert.Contains("client_id=cid&scopes=chat%3Aread", twitch.Calls[0].Body);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", twitch.Calls[^1].Body);
    }

    [Fact]
    public async Task ARefusal_OrARunOutCode_IsNoSignIn()
    {
        var twitch = new FakeTwitch { Answer = (_, _, _) => No("access_denied") };
        var code = new TwitchDeviceCode("dev", "X", "", 30, 5);

        Assert.Null(await Auth(twitch).WaitAsync("cid", code));
        Assert.Single(twitch.Calls);

        twitch.Calls.Clear();
        twitch.Answer = (_, _, _) => No("authorization_pending");
        Assert.Null(await Auth(twitch).WaitAsync("cid", code));
        Assert.Equal(6, twitch.Calls.Count);   // 30 s of life, asked every 5 s

        Assert.Null(await Auth(twitch).StartAsync("wrong"));
    }

    [Fact]
    public async Task ACall_WithARunOutToken_IsRenewed_AndRepeated()
    {
        var profiles = Profiles();
        var twitch = new FakeTwitch();
        twitch.Answer = (url, auth, _) =>
            url.EndsWith("/oauth2/token") ? Pair("new", "renew-2")
            : auth == "Bearer new" ? (HttpStatusCode.OK, "{\"data\":[{}]}")
            : (HttpStatusCode.Unauthorized, "{}");
        var tokens = new TwitchTokenSource(profiles, Auth(twitch), new HttpClient(twitch));
        using var service = new TwitchService(new HttpClient(new TwitchTokenHandler(tokens, twitch)), tokens);
        service.SetHelixCredentials("cid", "42", "old");

        Assert.True((await service.CreateStreamMarkerAsync("here"))!.Success);
        Assert.True((await service.CreateStreamMarkerAsync("again"))!.Success);

        Assert.Single(twitch.Calls, c => c.Url.EndsWith("/oauth2/token"));
        Assert.Equal("Bearer new", twitch.Calls[^1].Auth);
        Assert.Contains("here", twitch.Calls[^2].Body);      // the repeated call carries what the first one did

        // the spent renewal token is gone from disk, and neither token is there in the clear
        var reloaded = new ProfileService(_dir, new SecretProtectionService()).GetTwitchSettings();
        Assert.Equal(("new", "renew-2"), (reloaded.OAuthToken, reloaded.RefreshToken));
        string onDisk = File.ReadAllText(Path.Combine(_dir, "settings.json"));
        Assert.DoesNotContain("renew-2", onDisk);
    }

    [Fact]
    public async Task APastedToken_IsLeftAlone()
    {
        var profiles = Profiles("pasted", refresh: null);
        var twitch = new FakeTwitch { Answer = (_, _, _) => (HttpStatusCode.Unauthorized, "{}") };
        var tokens = new TwitchTokenSource(profiles, Auth(twitch), new HttpClient(twitch));

        Assert.Equal("pasted", await tokens.CurrentAsync("oauth:pasted"));
        Assert.Null(await tokens.RefreshAsync("pasted"));
        Assert.Empty(twitch.Calls);
    }

    [Fact]
    public async Task BeforeConnecting_ARunOutSignIn_IsRenewed()
    {
        var profiles = Profiles();
        var twitch = new FakeTwitch { Answer = (url, _, _) => url.EndsWith("/validate") ? (HttpStatusCode.Unauthorized, "{}") : Pair("new", "renew-2") };
        var tokens = new TwitchTokenSource(profiles, Auth(twitch), new HttpClient(twitch));

        Assert.Equal("new", await tokens.CurrentAsync("old"));
        Assert.Equal("OAuth old", twitch.Calls[0].Auth);
        Assert.Equal("new", tokens.Latest("old"));           // a key still holding the old one gets the new one
    }

    [Fact]
    public void TheRenewalToken_StaysWithItsAccessToken_AndGoesWithIt()
    {
        var profiles = Profiles();

        profiles.SaveTwitchSettings(new TwitchSettingsModel { Channel = "other", ClientId = "cid", OAuthToken = "old" });
        Assert.Equal("renew-1", profiles.GetTwitchSettings().RefreshToken);

        profiles.SaveTwitchSettings(new TwitchSettingsModel { Channel = "other", ClientId = "cid", OAuthToken = "typed by hand" });
        Assert.Equal("", new ProfileService(_dir, new SecretProtectionService()).GetTwitchSettings().RefreshToken);
    }
}
