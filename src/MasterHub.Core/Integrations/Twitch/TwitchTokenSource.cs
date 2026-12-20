using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Keeps a sign-in alive: hands out the token to use and renews it when Twitch no longer takes it.</summary>
public interface ITwitchTokenSource
{
    /// <summary>The token to send in place of this one (itself, unless it has been renewed since).</summary>
    string Latest(string token);

    /// <summary>Before a new connection: the token is checked and, if it ran out, renewed.</summary>
    Task<string> CurrentAsync(string token, CancellationToken ct = default);

    /// <summary>Twitch turned this token down: a new one, or <c>null</c> when it cannot be renewed.</summary>
    Task<string?> RefreshAsync(string stale, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class TwitchTokenSource : ITwitchTokenSource
{
    private readonly IProfileService _profiles;
    private readonly TwitchDeviceAuth _auth;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string> _renewed = new(StringComparer.Ordinal);

    public TwitchTokenSource(IProfileService profiles, TwitchDeviceAuth auth, HttpClient http)
    {
        _profiles = profiles;
        _auth = auth;
        _http = http;
    }

    public string Latest(string token)
    {
        while (_renewed.TryGetValue(token, out var newer)) token = newer;
        return token;
    }

    public async Task<string> CurrentAsync(string token, CancellationToken ct = default)
    {
        token = Latest(Bare(token));
        var settings = _profiles.GetTwitchSettings();
        if (string.IsNullOrEmpty(settings.RefreshToken) || Bare(settings.OAuthToken) != token) return token;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
            request.Headers.TryAddWithoutValidation("Authorization", $"OAuth {token}");
            using var response = await _http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return await RefreshAsync(token, ct) ?? token;
        }
        catch (HttpRequestException ex) { AppLog.Ignored(ex); }
        return token;
    }

    public async Task<string?> RefreshAsync(string stale, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            string latest = Latest(stale);
            if (latest != stale) return latest;   // another call renewed it while this one waited

            // only the token signed in with a code is renewed: one pasted by hand has no renewal token
            var settings = _profiles.GetTwitchSettings();
            if (string.IsNullOrEmpty(settings.RefreshToken) || Bare(settings.OAuthToken) != stale) return null;

            var tokens = await _auth.RefreshAsync(settings.ClientId, settings.RefreshToken, ct);
            if (tokens == null) return null;

            // the old renewal token is spent: the new one goes to disk before anything uses the new access token
            settings.OAuthToken = tokens.AccessToken;
            settings.RefreshToken = tokens.RefreshToken;
            _profiles.SaveTwitchSettings(settings);
            _renewed[stale] = tokens.AccessToken;
            return tokens.AccessToken;
        }
        finally { _gate.Release(); }
    }

    internal static string Bare(string? token)
    {
        string t = token?.Trim() ?? "";
        return t.StartsWith("oauth:", StringComparison.OrdinalIgnoreCase) ? t[6..].Trim() : t;
    }
}
