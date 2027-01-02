using System.Net;
using System.Text.Json;
using System.Web;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>Signing in to Kick, and the keys for title, category and ads, against a pretend Kick.</summary>
public sealed class KickChannelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_kick_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class Stored(string token) : IKickTokenSource
    {
        public string Current => token;

        public Task<string?> RefreshAsync(string stale, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private static KickService Kick(RecordingHandler handler, string token = "tok") => new(new HttpClient(handler), new Stored(token));

    private static JsonElement Body(RecordingHandler.Captured request) => JsonDocument.Parse(request.Body).RootElement;

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }

    // ------------------------------------------------------------ title, category, ads

    [Fact]
    public async Task TheTitle_IsSet_WithoutAConnectedChat()
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.NoContent, ""));
        using var kick = Kick(handler);

        Assert.False((await kick.SetStreamTitleAsync("  Ranked  ")).IsFailure);

        var call = Assert.Single(handler.Requests);
        Assert.Equal(("PATCH", "https://api.kick.com/public/v1/channels", "Bearer tok"), (call.Method.Method, call.Url, call.Headers["Authorization"]));
        Assert.Equal("{\"stream_title\":\"Ranked\"}", call.Body);
    }

    [Fact]
    public async Task TheCategory_IsTheOneOfThatVeryName_NotTheFirst()
    {
        var handler = new RecordingHandler(r => r.Method == HttpMethod.Get
            ? (HttpStatusCode.OK, "{\"data\":[{\"id\":7,\"name\":\"Rust Console\"},{\"id\":9,\"name\":\"Rust\"}]}") : (HttpStatusCode.NoContent, ""));
        using var kick = Kick(handler);

        Assert.False((await kick.SetStreamCategoryAsync("rust")).IsFailure);

        Assert.StartsWith("https://api.kick.com/public/v2/categories?", handler.Requests[0].Url);
        Assert.Equal(9, Body(handler.Requests[1]).GetProperty("category_id").GetInt64());
    }

    [Fact]
    public async Task APartOfAName_IsSearchedFor_AndAnUnknownNameChangesNothing()
    {
        string found = "{\"data\":[{\"id\":3,\"name\":\"Just Chatting\"}]}";
        var handler = new RecordingHandler(r => r.Method != HttpMethod.Get ? (HttpStatusCode.NoContent, "")
            : (HttpStatusCode.OK, r.Url.Contains("/v1/") ? found : "{\"data\":[]}"));
        using var kick = Kick(handler);

        Assert.False((await kick.SetStreamCategoryAsync("chatting")).IsFailure);
        Assert.Equal(3, Body(handler.Requests[^1]).GetProperty("category_id").GetInt64());

        handler.Requests.Clear();
        found = "{\"data\":[]}";
        var answer = await kick.SetStreamCategoryAsync("no such game");
        Assert.Equal(ServiceText.Of("KickNoCategory", "no such game"), answer.Reason);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Theory]
    [InlineData(3, 7)]
    [InlineData(45, 45)]
    [InlineData(600, 90)]
    public async Task AnAdBreak_KeepsToTheLengthsKickTakes(int asked, int sent)
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.Accepted, "{}"));
        using var kick = Kick(handler);

        int started = 0;
        kick.AdStarted += () => started++;
        Assert.False((await kick.RunAdBreakAsync(asked)).IsFailure);
        Assert.Equal((1, sent), (started, kick.Ad!.Seconds));

        var call = Assert.Single(handler.Requests);
        Assert.Equal(("POST", "https://api.kick.com/public/v1/ads/ad-break"), (call.Method.Method, call.Url));
        Assert.Equal(sent, Body(call).GetProperty("break_duration_seconds").GetInt32());
        Assert.True(Body(call).GetProperty("id").TryGetGuid(out _));
    }

    [Theory]
    [InlineData(400, "{\"data\":\"CHANNEL_IS_NOT_LIVE\"}", "KickAdNotLive")]
    [InlineData(403, "{\"data\":\"CHANNEL_NOT_OPTED_IN\"}", "KickAdNotOptedIn")]
    [InlineData(403, "{\"data\":\"ADS_RESTRICTED\"}", "KickAdBlocked")]
    [InlineData(409, "{\"data\":\"AD_BREAK_ACTIVE\"}", "KickAdRunning")]
    [InlineData(429, "{\"data\":\"MAX_AD_BREAKS_REACHED\"}", "KickAdLimit")]
    [InlineData(409, "{\"data\":\"AUTO_ADS_ACTIVE\"}", "KickAdAutomatic")]
    [InlineData(403, "{\"data\":{},\"message\":\"Forbidden\"}", "KickNotAllowed")]
    [InlineData(401, "<html>", "KickSignInAgain")]
    public async Task ARefusedAd_SaysWhy(int status, string body, string reason)
    {
        using var kick = Kick(new RecordingHandler(_ => ((HttpStatusCode)status, body)));

        Assert.Equal(ServiceText.Of(reason), (await kick.RunAdBreakAsync()).Reason);
        Assert.Null(kick.Ad);
        Assert.NotEqual(reason, ServiceText.Of(reason));   // there is a text for it
    }

    [Fact]
    public async Task WithoutASignIn_OrWithAnEmptyKey_NothingIsSent()
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.OK, "{}"));
        using var nobody = Kick(handler, "");
        using var kick = Kick(handler);

        Assert.Equal(ServiceText.Of("KickSignIn"), (await nobody.SetStreamTitleAsync("x")).Reason);
        Assert.Equal(ServiceText.Of("KickSignIn"), (await nobody.SetStreamCategoryAsync("x")).Reason);
        Assert.Equal(ServiceText.Of("KickSignIn"), (await nobody.RunAdBreakAsync()).Reason);
        Assert.Equal(ServiceText.Of("KickNoText"), (await kick.SetStreamTitleAsync(" ")).Reason);
        Assert.Equal(ServiceText.Of("KickNoText"), (await kick.SetStreamCategoryAsync(null!)).Reason);
        Assert.Empty(handler.Requests);
    }

    // ------------------------------------------------------------ signing in

    private static async Task<(KickSignInOutcome Outcome, KickTokens? Tokens, string Page)> SignInAsync(KickSignIn signIn, Func<Uri, string, string> comeBack)
    {
        using var browser = new HttpClient();
        Task<string>? page = null;
        var (outcome, tokens) = await signIn.SignInAsync(" cid ", "secret", url =>
        {
            var asked = new Uri(url);
            string back = HttpUtility.ParseQueryString(asked.Query)["redirect_uri"]!;
            page = Task.Run(async () => await (await browser.GetAsync(comeBack(asked, back))).Content.ReadAsStringAsync());
        });
        return (outcome, tokens, await page!);
    }

    private static string State(Uri asked) => HttpUtility.ParseQueryString(asked.Query)["state"]!;

    [Fact]
    public async Task TheBrowser_ComesBackWithACode_WhichIsChangedForTokens()
    {
        var kick = new RecordingHandler(_ => (HttpStatusCode.OK, "{\"access_token\":\"a1\",\"refresh_token\":\"r1\",\"expires_in\":\"7200\"}"));
        var signIn = new KickSignIn(new HttpClient(kick), FreePort());
        Uri? opened = null;

        var (outcome, tokens, page) = await SignInAsync(signIn, (asked, back) =>
        {
            opened = asked;
            return $"{back}?code=the-code&state={State(asked)}";
        });

        Assert.Equal((KickSignInOutcome.SignedIn, new KickTokens("a1", "r1")), (outcome, tokens));
        Assert.Contains(WebUtility.HtmlEncode(ServiceText.Of("KickPageOk")), page);

        var query = HttpUtility.ParseQueryString(opened!.Query);
        Assert.Equal(("id.kick.com", "/oauth/authorize", "cid", "S256"), (opened.Host, opened.AbsolutePath, query["client_id"], query["code_challenge_method"]));
        Assert.Contains("channel:write", query["scope"]);
        Assert.DoesNotContain("secret", opened.ToString());

        var call = Assert.Single(kick.Requests);
        var form = HttpUtility.ParseQueryString(call.Body);
        Assert.Equal("https://id.kick.com/oauth/token", call.Url);
        Assert.Equal(("authorization_code", "the-code", "cid", "secret", signIn.RedirectAddress),
            (form["grant_type"], form["code"], form["client_id"], form["client_secret"], form["redirect_uri"]));
        string challenge = System.Buffers.Text.Base64Url.EncodeToString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(form["code_verifier"]!)));
        Assert.Equal(challenge, query["code_challenge"]);
    }

    [Fact]
    public async Task ACodeFromSomewhereElse_IsNotTaken()
    {
        var kick = new RecordingHandler(_ => (HttpStatusCode.OK, "{\"access_token\":\"a1\"}"));
        var signIn = new KickSignIn(new HttpClient(kick), FreePort(), TimeSpan.FromSeconds(1));

        var (outcome, tokens, _) = await SignInAsync(signIn, (_, back) => $"{back}?code=foreign&state=guessed");

        Assert.Equal((KickSignInOutcome.TimedOut, null), (outcome, tokens));
        Assert.Empty(kick.Requests);
    }

    [Fact]
    public async Task ANo_InTheBrowser_AndANo_FromKick_AreToldApart()
    {
        var kick = new RecordingHandler(_ => (HttpStatusCode.BadRequest, "{\"error\":\"Invalid request\"}"));

        var denied = await SignInAsync(new KickSignIn(new HttpClient(kick), FreePort()), (asked, back) => $"{back}?error=access_denied&state={State(asked)}");
        Assert.Equal(KickSignInOutcome.Denied, denied.Outcome);
        Assert.Empty(kick.Requests);

        var refused = await SignInAsync(new KickSignIn(new HttpClient(kick), FreePort()), (asked, back) => $"{back}?code=c&state={State(asked)}");
        Assert.Equal(KickSignInOutcome.Refused, refused.Outcome);
        Assert.DoesNotContain(WebUtility.HtmlEncode(ServiceText.Of("KickPageOk")), refused.Page);
    }

    [Fact]
    public async Task ACancelledSignIn_FreesThePort_AndATakenPortIsSaid()
    {
        int port = FreePort();
        var signIn = new KickSignIn(new HttpClient(new RecordingHandler(_ => (HttpStatusCode.OK, "{}"))), port);
        using var cancel = new CancellationTokenSource();

        var waiting = signIn.SignInAsync("cid", "secret", _ => { }, cancel.Token);
        Assert.Equal(KickSignInOutcome.PortTaken, (await signIn.SignInAsync("cid", "secret", _ => Assert.Fail("opened"))).Outcome);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        using var again = new HttpListener();
        again.Prefixes.Add($"http://localhost:{port}/");
        again.Start();
    }

    // ------------------------------------------------------------ staying signed in

    private ProfileService Profiles(string? refresh = "renew-1")
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        profiles.SaveKickSettings(new KickSettingsModel { Channel = "me", ClientId = "cid", ClientSecret = "app-secret", AuthToken = "old", RefreshToken = refresh });
        return profiles;
    }

    [Fact]
    public async Task ARunOutToken_IsRenewed_TheCallRepeated_AndTheNewPairKeptSealed()
    {
        var profiles = Profiles();
        var handler = new RecordingHandler(r =>
            r.Url.EndsWith("/oauth/token") ? (HttpStatusCode.OK, "{\"access_token\":\"new\",\"refresh_token\":\"renew-2\"}")
            : r.Headers["Authorization"] == "Bearer new" ? (HttpStatusCode.NoContent, "") : (HttpStatusCode.Unauthorized, "{}"));
        var tokens = new KickTokenSource(profiles, new KickSignIn(new HttpClient(handler)));
        using var kick = new KickService(new HttpClient(new RenewingTokenHandler("api.kick.com", t => t, tokens.RefreshAsync, handler)), tokens);

        Assert.False((await kick.SetStreamTitleAsync("one")).IsFailure);
        Assert.False((await kick.SetStreamTitleAsync("two")).IsFailure);

        var renewal = Assert.Single(handler.Requests, r => r.Url.EndsWith("/oauth/token"));
        Assert.Equal("grant_type=refresh_token&client_id=cid&client_secret=app-secret&refresh_token=renew-1", renewal.Body);
        Assert.Contains("one", handler.Requests[^2].Body);

        var reloaded = new ProfileService(_dir, new SecretProtectionService()).GetKickSettings();
        Assert.Equal(("new", "renew-2", "cid", "app-secret"), (reloaded.AuthToken, reloaded.RefreshToken, reloaded.ClientId, reloaded.ClientSecret));
        string onDisk = File.ReadAllText(Path.Combine(_dir, "settings.json"));
        Assert.DoesNotContain("renew-2", onDisk);
        Assert.DoesNotContain("app-secret", onDisk);
    }

    [Fact]
    public async Task APastedToken_IsLeftAlone_AndTheRenewalTokenGoesWithItsAccessToken()
    {
        var handler = new RecordingHandler(_ => (HttpStatusCode.Unauthorized, "{}"));
        var profiles = Profiles(refresh: null);
        Assert.Null(await new KickTokenSource(profiles, new KickSignIn(new HttpClient(handler))).RefreshAsync("old"));
        Assert.Empty(handler.Requests);

        profiles = Profiles();
        profiles.SaveKickSettings(new KickSettingsModel { Channel = "other", AuthToken = "old" });
        Assert.Equal("renew-1", profiles.GetKickSettings().RefreshToken);
        profiles.SaveKickSettings(new KickSettingsModel { Channel = "other", AuthToken = "typed by hand" });
        Assert.Equal("", profiles.GetKickSettings().RefreshToken);
    }
}
