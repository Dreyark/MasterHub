using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>A code the user types on twitch.tv to let this program in.</summary>
public sealed record TwitchDeviceCode(string DeviceCode, string UserCode, string VerificationUri, int ExpiresIn, int Interval);

/// <summary>An access token (about four hours) and the token that renews it (good once).</summary>
public sealed record TwitchTokens(string AccessToken, string RefreshToken);

/// <summary>
/// Signing in to Twitch with a code (device code flow) and renewing the sign-in. No client secret: the application is
/// registered as a public client, and its Client ID is the user's own.
/// </summary>
public sealed class TwitchDeviceAuth
{
    /// <summary>What the keys and the settings card need: chat, clips, markers, ads, raids and the moderation switches.</summary>
    public const string Scopes = "chat:read chat:edit clips:edit channel:manage:broadcast channel:manage:raids channel:edit:commercial channel:manage:ads " +
                                 "moderator:manage:chat_settings moderator:manage:chat_messages moderator:manage:shield_mode";

    private const string DeviceUrl = "https://id.twitch.tv/oauth2/device";
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";

    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public TwitchDeviceAuth(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Asks for a code; <c>null</c> when Twitch refuses (a wrong Client ID) or does not answer.</summary>
    public async Task<TwitchDeviceCode?> StartAsync(string clientId, CancellationToken ct = default)
    {
        var (ok, root) = await PostAsync(DeviceUrl, new() { ["client_id"] = clientId.Trim(), ["scopes"] = Scopes }, ct);
        if (!ok) return null;

        string device = Text(root, "device_code"), user = Text(root, "user_code");
        if (device.Length == 0 || user.Length == 0) return null;
        return new TwitchDeviceCode(device, user, Text(root, "verification_uri"),
            Number(root, "expires_in", 1800), Math.Max(1, Number(root, "interval", 5)));
    }

    /// <summary>Waits until the code is typed in; <c>null</c> when it is turned down or runs out.</summary>
    public async Task<TwitchTokens?> WaitAsync(string clientId, TwitchDeviceCode code, CancellationToken ct = default)
    {
        int interval = code.Interval;
        for (int waited = interval; waited <= code.ExpiresIn; waited += interval)
        {
            await _delay(TimeSpan.FromSeconds(interval), ct);
            var (ok, root) = await PostAsync(TokenUrl, new()
            {
                ["client_id"] = clientId.Trim(),
                ["scopes"] = Scopes,
                ["device_code"] = code.DeviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            }, ct);
            if (ok) return Tokens(root);

            string why = Text(root, "message");
            if (why == "slow_down") interval += 5;
            else if (why.Length > 0 && why != "authorization_pending") return null; // no message: the network, try again
        }
        return null;
    }

    /// <summary>A new pair for an old renewal token, or <c>null</c> when it is no longer good.</summary>
    public async Task<TwitchTokens?> RefreshAsync(string clientId, string refreshToken, CancellationToken ct = default)
    {
        var (ok, root) = await PostAsync(TokenUrl, new()
        {
            ["client_id"] = clientId.Trim(),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        }, ct);
        return ok ? Tokens(root) : null;
    }

    private static TwitchTokens? Tokens(JsonElement root)
    {
        string access = Text(root, "access_token"), refresh = Text(root, "refresh_token");
        return access.Length == 0 ? null : new TwitchTokens(access, refresh);
    }

    private async Task<(bool Ok, JsonElement Root)> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _http.PostAsync(url, content, ct);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return (response.IsSuccessStatusCode, json.RootElement.Clone());
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return (false, default);
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int Number(JsonElement root, string name, int fallback) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : fallback;
}
