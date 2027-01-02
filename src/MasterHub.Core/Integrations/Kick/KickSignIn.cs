using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Kick;

/// <summary>What a sign-in gives: the token for the calls and the one that renews it.</summary>
public sealed record KickTokens(string AccessToken, string RefreshToken);

public enum KickSignInOutcome
{
    SignedIn,
    /// <summary>Nobody allowed the access in time.</summary>
    TimedOut,
    /// <summary>The access was turned down in the browser.</summary>
    Denied,
    /// <summary>Kick gave no token: wrong app data, or no answer.</summary>
    Refused,
    /// <summary>Another program holds the port that the browser comes back to.</summary>
    PortTaken
}

/// <summary>
/// Signing in to Kick with the user's own Kick app (OAuth 2.1, authorization code with PKCE). The browser comes back to a page on this
/// PC only. Kick asks for the app's secret even with PKCE, so it cannot ship with MasterHub.
/// </summary>
public sealed class KickSignIn
{
    /// <summary>What the keys need: reading the channel, title and category, chat, ads.</summary>
    public const string Scopes = "user:read channel:read channel:write chat:write ads:write";

    private const int DefaultPort = 8891;
    private const string CallbackPath = "/kick";
    private const string AuthorizeUrl = "https://id.kick.com/oauth/authorize";
    private const string TokenUrl = "https://id.kick.com/oauth/token";

    private readonly HttpClient _http;
    private readonly int _port;
    private readonly TimeSpan _patience;

    public KickSignIn(HttpClient http, int port = DefaultPort, TimeSpan? patience = null)
    {
        _http = http;
        _port = port;
        _patience = patience ?? TimeSpan.FromMinutes(3);
    }

    /// <summary>The address to enter in the Kick app; it has to match to the letter.</summary>
    public string RedirectAddress => $"http://localhost:{_port}{CallbackPath}";

    public async Task<(KickSignInOutcome Outcome, KickTokens? Tokens)> SignInAsync(
        string clientId, string clientSecret, Action<string> openBrowser, CancellationToken ct = default)
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{_port}/");
        try { listener.Start(); }
        catch (HttpListenerException ex)
        {
            AppLog.Ignored(ex);
            return (KickSignInOutcome.PortTaken, null);
        }

        string verifier = RandomText(), state = RandomText();
        openBrowser(PageToOpen(clientId.Trim(), verifier, state));

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_patience);
        HttpListenerContext browser;
        try { browser = await WaitForBrowserAsync(listener, state, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (KickSignInOutcome.TimedOut, null); }

        KickTokens? tokens = null;
        string? code = browser.Request.QueryString["code"];
        if (!string.IsNullOrEmpty(code))
        {
            tokens = await TokensAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["client_id"] = clientId.Trim(),
                ["client_secret"] = clientSecret.Trim(),
                ["redirect_uri"] = RedirectAddress,
                ["code_verifier"] = verifier
            }, ct);
        }

        Answer(browser, tokens != null);
        return tokens != null ? (KickSignInOutcome.SignedIn, tokens)
            : (string.IsNullOrEmpty(code) ? KickSignInOutcome.Denied : KickSignInOutcome.Refused, null);
    }

    /// <summary>A new pair for an old renewal token, or <c>null</c> when it is no longer good.</summary>
    public Task<KickTokens?> RefreshAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct = default) => TokensAsync(new()
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = clientId.Trim(),
        ["client_secret"] = clientSecret.Trim(),
        ["refresh_token"] = refreshToken
    }, ct);

    private string PageToOpen(string clientId, string verifier, string state)
    {
        string challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return $"{AuthorizeUrl}?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(RedirectAddress)}" +
               $"&scope={Uri.EscapeDataString(Scopes)}&code_challenge={challenge}&code_challenge_method=S256&state={state}";
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Waits for the answer to this very sign-in; anything else that knocks (an icon, another page) is sent away.</summary>
    private static async Task<HttpListenerContext> WaitForBrowserAsync(HttpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            var next = listener.GetContextAsync();
            _ = next.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);   // it fails when the listener closes
            var context = await next.WaitAsync(ct);
            if (context.Request.Url?.AbsolutePath == CallbackPath && context.Request.QueryString["state"] == state) return context;

            context.Response.StatusCode = (int)HttpStatusCode.NotFound;
            context.Response.Close();
        }
    }

    private static void Answer(HttpListenerContext browser, bool signedIn)
    {
        try
        {
            string title = WebUtility.HtmlEncode(ServiceText.Of(signedIn ? "KickPageOk" : "SpotifyPageFail"));
            string hint = WebUtility.HtmlEncode(ServiceText.Of("SpotifyPageClose"));
            byte[] page = Encoding.UTF8.GetBytes("<!doctype html><html><head><meta charset=\"utf-8\"></head>" +
                "<body style=\"font-family:Segoe UI,sans-serif;text-align:center;padding:60px;background:#121212;color:#fff\">" +
                $"<h1>{title}</h1><p>{hint}</p></body></html>");
            browser.Response.StatusCode = signedIn ? 200 : 400;
            browser.Response.ContentType = "text/html; charset=utf-8";
            browser.Response.Close(page, willBlock: true);
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { AppLog.Ignored(ex); }
    }

    private async Task<KickTokens?> TokensAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _http.PostAsync(TokenUrl, content, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string access = Text(json.RootElement, "access_token");
            return access.Length == 0 ? null : new KickTokens(access, Text(json.RootElement, "refresh_token"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
