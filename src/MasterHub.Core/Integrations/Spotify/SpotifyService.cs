namespace MasterHub.Core.Integrations.Spotify;

using MasterHub.Core.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Profiles;
using MasterHub.Core.SystemControl;

public partial class SpotifyService : ISpotifyService
{
    private const string AccountsBaseUrl = "https://accounts.spotify.com";
    private const string ApiBaseUrl = "https://api.spotify.com/v1";
    private const string DefaultRedirectUri = "http://127.0.0.1:8888/callback/";

    private readonly IProfileService _profileService;
    private readonly ISystemControlService _systemControl;
    private readonly HttpClient _httpClient;
    private readonly object _lock = new();

    private SpotifySettingsModel _settings = new();
    private Timer? _pollTimer;
    private bool _isPolling;

    public bool IsConnected => !string.IsNullOrEmpty(_settings.AccessToken) &&
                               (_settings.TokenExpiresAtUtc == null || _settings.TokenExpiresAtUtc > DateTime.UtcNow.AddMinutes(1) || !string.IsNullOrEmpty(_settings.RefreshToken));

    public bool IsPlaying { get; private set; }
    public bool IsShuffle { get; private set; }
    public SpotifyRepeatMode RepeatMode { get; private set; } = SpotifyRepeatMode.Off;
    public bool IsCurrentTrackLiked { get; private set; }
    public string? CurrentTrackId { get; private set; }
    public string? CurrentTrackTitle { get; private set; }
    public string? CurrentTrackArtist { get; private set; }
    public string? CurrentAlbumTitle { get; private set; }
    public string? CurrentAlbumArtUrl { get; private set; }
    public int VolumePercent { get; private set; } = 100;

    public SpotifyPlaybackState CurrentState => new(
        IsPlaying,
        IsShuffle,
        RepeatMode,
        IsCurrentTrackLiked,
        CurrentTrackId,
        CurrentTrackTitle,
        CurrentTrackArtist,
        CurrentAlbumTitle,
        CurrentAlbumArtUrl,
        VolumePercent,
        IsConnected);

    public event Action<bool>? ConnectionStateChanged;
    public event Action<SpotifyPlaybackState>? PlaybackStateChanged;

    private const string DesktopProcess = "Spotify";

    public SpotifyService(IProfileService profileService, ISystemControlService systemControl)
        : this(profileService, systemControl, new HttpClientHandler())
    {
    }

    /// <summary>Tests answer the requests themselves.</summary>
    internal SpotifyService(IProfileService profileService, ISystemControlService systemControl, HttpMessageHandler http)
    {
        _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
        _systemControl = systemControl ?? throw new ArgumentNullException(nameof(systemControl));

        _httpClient = new HttpClient(http)
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
    }

    public void Configure(SpotifySettingsModel settings)
    {
        lock (_lock)
        {
            _settings = settings ?? new SpotifySettingsModel();

            if (_settings.AutoConnect)
            {
                StartMonitoring();
            }
            else
            {
                StopMonitoring();
            }
        }
    }

    public async Task<(bool Success, string Message)> StartPkceLoginAsync(Action<string> openBrowserCallback, CancellationToken ct = default)
    {
        string clientId = _settings.ClientId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return (false, ServiceText.Of("SpotifyNoClientId"));
        }

        HttpListener? listener = null;
        try
        {
            string codeVerifier = GenerateCodeVerifier();
            string codeChallenge = GenerateCodeChallenge(codeVerifier);
            // Parametr "state" chroni callback przed wstrzyknięciem cudzego kodu autoryzacji (CSRF logowania OAuth).
            string oauthState = GenerateCodeVerifier();

            listener = new HttpListener();
            listener.Prefixes.Add(DefaultRedirectUri);
            listener.Start();

            string scope = Uri.EscapeDataString("user-modify-playback-state user-read-playback-state user-read-currently-playing user-library-read user-library-modify playlist-read-private playlist-read-collaborative playlist-modify-public playlist-modify-private");
            string authUrl = $"{AccountsBaseUrl}/authorize?client_id={Uri.EscapeDataString(clientId)}&response_type=code&redirect_uri={Uri.EscapeDataString(DefaultRedirectUri)}&code_challenge_method=S256&code_challenge={Uri.EscapeDataString(codeChallenge)}&state={Uri.EscapeDataString(oauthState)}&scope={scope}";

            openBrowserCallback?.Invoke(authUrl);

            var contextTask = listener.GetContextAsync();
            var completedTask = await Task.WhenAny(contextTask, Task.Delay(TimeSpan.FromMinutes(2), ct));

            if (completedTask != contextTask)
            {
                return (false, ServiceText.Of("SpotifyLoginTimeout"));
            }

            var context = await contextTask;
            string? code = context.Request.QueryString["code"];
            string? error = context.Request.QueryString["error"];

            if (!string.Equals(context.Request.QueryString["state"], oauthState, StringComparison.Ordinal))
            {
                code = null;
                error = ServiceText.Of("SpotifyState");
            }

            // Wyślij stronę z podziękowaniem do przeglądarki użytkownika
            byte[] responseBytes;
            if (!string.IsNullOrEmpty(code))
            {
                string html = $"<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:Segoe UI,sans-serif;text-align:center;padding:60px;background:#121212;color:#FFFFFF;\"><h1 style=\"color:#1DB954;font-size:32px;\">✔ {WebUtility.HtmlEncode(ServiceText.Of("SpotifyPageOk"))}</h1><p style=\"font-size:16px;color:#B3B3B3;\">{WebUtility.HtmlEncode(ServiceText.Of("SpotifyPageClose"))}</p></body></html>";
                responseBytes = Encoding.UTF8.GetBytes(html);
                context.Response.StatusCode = 200;
            }
            else
            {
                string html = $"<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:Segoe UI,sans-serif;text-align:center;padding:60px;background:#121212;color:#FFFFFF;\"><h1 style=\"color:#EF4444;font-size:32px;\">✖ {WebUtility.HtmlEncode(ServiceText.Of("SpotifyPageFail"))}</h1><p style=\"font-size:16px;color:#B3B3B3;\">{WebUtility.HtmlEncode(error ?? ServiceText.Of("SpotifyPageNoCode"))}</p></body></html>";
                responseBytes = Encoding.UTF8.GetBytes(html);
                context.Response.StatusCode = 400;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = responseBytes.Length;
            await context.Response.OutputStream.WriteAsync(responseBytes, ct);
            context.Response.OutputStream.Close();

            if (string.IsNullOrEmpty(code))
            {
                return (false, ServiceText.Of("SpotifyDenied", error ?? ServiceText.Of("Unknown")));
            }

            // Wymiana Authorization Code na Access Token i Refresh Token
            var tokenReq = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = DefaultRedirectUri,
                ["client_id"] = clientId,
                ["code_verifier"] = codeVerifier
            };

            if (!string.IsNullOrWhiteSpace(_settings.ClientSecret))
            {
                tokenReq["client_secret"] = _settings.ClientSecret.Trim();
            }

            using var postContent = new FormUrlEncodedContent(tokenReq);
            using var tokenResp = await _httpClient.PostAsync($"{AccountsBaseUrl}/api/token", postContent, ct);

            string tokenJson = await tokenResp.Content.ReadAsStringAsync(ct);
            if (!tokenResp.IsSuccessStatusCode)
            {
                return (false, ServiceText.Of("SpotifyToken", (int)tokenResp.StatusCode, tokenJson));
            }

            using var doc = JsonDocument.Parse(tokenJson);
            string accessToken = doc.RootElement.GetProperty("access_token").GetString() ?? "";
            string refreshToken = doc.RootElement.TryGetProperty("refresh_token", out var rf) ? rf.GetString() ?? "" : "";
            int expiresIn = doc.RootElement.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600;

            _settings.AccessToken = accessToken;
            if (!string.IsNullOrEmpty(refreshToken))
            {
                _settings.RefreshToken = refreshToken;
            }
            _settings.TokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn - 60);

            _profileService.SaveSpotifySettings(_settings);
            ConnectionStateChanged?.Invoke(true);

            await RefreshPlaybackStateAsync(ct);
            StartMonitoring();

            return (true, ServiceText.Of("SpotifyConnected"));
        }
        catch (Exception ex)
        {
            return (false, ServiceText.Of("SpotifyLogin", ex.Message));
        }
        finally
        {
            try
            {
                listener?.Stop();
                listener?.Close();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
    }

    public Task DisconnectAsync()
    {
        lock (_lock)
        {
            StopMonitoring();
            _settings.AccessToken = "";
            _settings.RefreshToken = "";
            _settings.TokenExpiresAtUtc = null;
            _profileService.SaveSpotifySettings(_settings);

            IsPlaying = false;
            CurrentTrackId = null;
            CurrentTrackTitle = null;
            CurrentTrackArtist = null;
            CurrentAlbumTitle = null;
            CurrentAlbumArtUrl = null;

            ConnectionStateChanged?.Invoke(false);
            PlaybackStateChanged?.Invoke(CurrentState);
        }
        return Task.CompletedTask;
    }

    private async Task<bool> EnsureAccessTokenAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_settings.AccessToken) &&
            _settings.TokenExpiresAtUtc.HasValue &&
            _settings.TokenExpiresAtUtc.Value > DateTime.UtcNow.AddMinutes(1))
        {
            return true;
        }

        string refreshToken = _settings.RefreshToken?.Trim() ?? "";
        string clientId = _settings.ClientId?.Trim() ?? "";
        if (string.IsNullOrEmpty(refreshToken) || string.IsNullOrEmpty(clientId))
        {
            return false;
        }

        try
        {
            var reqData = new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = clientId
            };

            if (!string.IsNullOrWhiteSpace(_settings.ClientSecret))
            {
                reqData["client_secret"] = _settings.ClientSecret.Trim();
            }

            using var content = new FormUrlEncodedContent(reqData);
            using var resp = await _httpClient.PostAsync($"{AccountsBaseUrl}/api/token", content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return false;
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            _settings.AccessToken = doc.RootElement.GetProperty("access_token").GetString() ?? "";

            if (doc.RootElement.TryGetProperty("refresh_token", out var newRf))
            {
                string r = newRf.GetString() ?? "";
                if (!string.IsNullOrEmpty(r)) _settings.RefreshToken = r;
            }

            int expiresIn = doc.RootElement.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600;
            _settings.TokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn - 60);

            _profileService.SaveSpotifySettings(_settings);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Could not refresh the token: {ex.Message}");
            return false;
        }
    }

    private DateTime _rateLimitedUntilUtc = DateTime.MinValue;

    // What the last request told us; the poll planner uses it to decide when to ask next (T-34 #3).
    private SpotifyPollOutcome _lastOutcome = SpotifyPollOutcome.Failed;
    private long _progressMs;
    private long _durationMs;

    public async Task<SpotifyPlaybackState?> RefreshPlaybackStateAsync(CancellationToken ct = default)
    {
        _lastOutcome = SpotifyPollOutcome.Failed;   // every path that does not reach the end below counts as a failed request

        // Spotify zwraca 429 przy zbyt czestym odpytywaniu; honorujemy Retry-After zamiast dalej bombardowac API.
        if (DateTime.UtcNow < _rateLimitedUntilUtc)
        {
            return CurrentState;
        }

        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (!hasAuth)
        {
            return CurrentState;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBaseUrl}/me/player");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.StatusCode == (HttpStatusCode)429)
            {
                double wait = resp.Headers.RetryAfter?.Delta?.TotalSeconds ?? 5;
                _rateLimitedUntilUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(wait, 1, 300));
                return CurrentState;
            }

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                // token uniewazniony (np. cofniety dostep) - wymus odswiezenie przy nastepnym cyklu
                _settings.TokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
                return CurrentState;
            }

            if (resp.StatusCode == HttpStatusCode.NoContent)
            {
                IsPlaying = false;
                _lastOutcome = SpotifyPollOutcome.NoPlayback;
                _progressMs = _durationMs = 0;
                PlaybackStateChanged?.Invoke(CurrentState);
                return CurrentState;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return CurrentState;
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("is_playing", out var ip))
            {
                IsPlaying = ip.GetBoolean();
            }

            if (root.TryGetProperty("shuffle_state", out var sh))
            {
                IsShuffle = sh.GetBoolean();
            }

            if (root.TryGetProperty("repeat_state", out var rep))
            {
                string rStr = rep.GetString() ?? "off";
                RepeatMode = rStr.ToLowerInvariant() switch
                {
                    "track" => SpotifyRepeatMode.Track,
                    "context" => SpotifyRepeatMode.Context,
                    _ => SpotifyRepeatMode.Off
                };
            }

            ReadVolume(root);

            _progressMs = root.TryGetProperty("progress_ms", out var prog) && prog.ValueKind == JsonValueKind.Number && prog.TryGetInt64(out long p) ? p : 0;
            _durationMs = 0;

            string? newTrackId = null;
            if (root.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object)
            {
                if (item.TryGetProperty("duration_ms", out var dur) && dur.ValueKind == JsonValueKind.Number && dur.TryGetInt64(out long d)) _durationMs = d;
                if (item.TryGetProperty("id", out var idProp)) newTrackId = idProp.GetString();
                if (item.TryGetProperty("name", out var nameProp)) CurrentTrackTitle = nameProp.GetString();

                if (item.TryGetProperty("artists", out var artists) && artists.GetArrayLength() > 0)
                {
                    CurrentTrackArtist = artists[0].GetProperty("name").GetString();
                }

                if (item.TryGetProperty("album", out var album))
                {
                    if (album.TryGetProperty("name", out var albName)) CurrentAlbumTitle = albName.GetString();
                    if (album.TryGetProperty("images", out var images) && images.GetArrayLength() > 0)
                    {
                        CurrentAlbumArtUrl = images[0].GetProperty("url").GetString();
                    }
                }
            }

            // Jeśli identyfikator utworu się zmienił, sprawdź czy jest w Ulubionych (Liked Songs)
            if (!string.IsNullOrEmpty(newTrackId) && newTrackId != CurrentTrackId)
            {
                CurrentTrackId = newTrackId;
                IsCurrentTrackLiked = await CheckIfTrackIsLikedAsync(newTrackId, ct);
            }
            else if (string.IsNullOrEmpty(newTrackId))
            {
                CurrentTrackId = null;
                IsCurrentTrackLiked = false;
            }

            _lastOutcome = SpotifyPollOutcome.Playback;
            PlaybackStateChanged?.Invoke(CurrentState);
            return CurrentState;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Failed: RefreshPlaybackState: {ex.Message}");
            return CurrentState;
        }
    }

    /// <summary>When to poll again after the last request (see <see cref="SpotifyPollPlanner"/>).</summary>
    private TimeSpan NextPollDelay()
    {
        var limited = _rateLimitedUntilUtc - DateTime.UtcNow;
        return SpotifyPollPlanner.Next(
            TimeSpan.FromSeconds(Math.Max(1, _settings.StatusPollIntervalSeconds)),
            _lastOutcome, IsPlaying, _progressMs, _durationMs,
            limited > TimeSpan.Zero ? limited : TimeSpan.Zero);
    }

    private async Task<bool> CheckIfTrackIsLikedAsync(string trackId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(trackId) || string.IsNullOrEmpty(_settings.AccessToken)) return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBaseUrl}/me/library/contains?uris={TrackUri(trackId)}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                string json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.GetArrayLength() > 0)
                {
                    return doc.RootElement[0].GetBoolean();
                }
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        return false;
    }

    public async Task<bool> ToggleShuffleAsync(CancellationToken ct = default)
    {
        bool targetState = !IsShuffle;
        bool hasAuth = await EnsureAccessTokenAsync(ct);

        if (hasAuth)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/player/shuffle?state={targetState.ToString().ToLowerInvariant()}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    IsShuffle = targetState;
                    PlaybackStateChanged?.Invoke(CurrentState);
                    TriggerFastStateRefresh();
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SpotifyService] API failed: ToggleShuffle: {ex.Message}");
            }
        }

        // Fallback do skrótu pulpitu Windows (Spotify Desktop: Ctrl+S)
        if (_settings.FallbackToDesktopHotkeys && await _systemControl.SendHotkeyToAppAsync(DesktopProcess, "Ctrl+S", ct))
        {
            IsShuffle = targetState;
            PlaybackStateChanged?.Invoke(CurrentState);
            return true;
        }

        return false;
    }

    public async Task<bool> SetShuffleAsync(bool enable, CancellationToken ct = default)
    {
        if (IsShuffle == enable) return true;
        return await ToggleShuffleAsync(ct);
    }

    public async Task<SpotifyRepeatMode> ToggleRepeatAsync(CancellationToken ct = default)
    {
        var nextMode = RepeatMode switch
        {
            SpotifyRepeatMode.Off => SpotifyRepeatMode.Context,
            SpotifyRepeatMode.Context => SpotifyRepeatMode.Track,
            _ => SpotifyRepeatMode.Off
        };

        string stateStr = nextMode switch
        {
            SpotifyRepeatMode.Track => "track",
            SpotifyRepeatMode.Context => "context",
            _ => "off"
        };

        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (hasAuth)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/player/repeat?state={stateStr}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    RepeatMode = nextMode;
                    PlaybackStateChanged?.Invoke(CurrentState);
                    TriggerFastStateRefresh();
                    return nextMode;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SpotifyService] API failed: ToggleRepeat: {ex.Message}");
            }
        }

        // Fallback do skrótu pulpitu Windows (Spotify Desktop: Ctrl+R)
        if (_settings.FallbackToDesktopHotkeys && await _systemControl.SendHotkeyToAppAsync(DesktopProcess, "Ctrl+R", ct))
        {
            RepeatMode = nextMode;
            PlaybackStateChanged?.Invoke(CurrentState);
            return nextMode;
        }

        return RepeatMode;
    }

    public async Task<bool> SetRepeatModeAsync(SpotifyRepeatMode mode, CancellationToken ct = default)
    {
        if (RepeatMode == mode) return true;
        var res = await ToggleRepeatAsync(ct);
        return res == mode;
    }

    public async Task<bool> ToggleLikeTrackAsync(CancellationToken ct = default)
    {
        await RefreshPlaybackStateAsync(ct);   // the last look may be from before the song changed
        if (IsCurrentTrackLiked)
        {
            return await UnlikeCurrentTrackAsync(ct);
        }
        else
        {
            return await LikeCurrentTrackAsync(ct);
        }
    }

    public async Task<bool> LikeCurrentTrackAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(CurrentTrackId)) return false;
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (!hasAuth) return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/library?uris={TrackUri(CurrentTrackId)}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                IsCurrentTrackLiked = true;
                PlaybackStateChanged?.Invoke(CurrentState);
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Failed: LikeTrack: {ex.Message}");
        }

        return false;
    }

    public async Task<bool> UnlikeCurrentTrackAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(CurrentTrackId)) return false;
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (!hasAuth) return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Delete, $"{ApiBaseUrl}/me/library?uris={TrackUri(CurrentTrackId)}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                IsCurrentTrackLiked = false;
                PlaybackStateChanged?.Invoke(CurrentState);
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Failed: UnlikeTrack: {ex.Message}");
        }

        return false;
    }

    public async Task<bool> PlayPauseAsync(CancellationToken ct = default)
    {
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (hasAuth)
        {
            try
            {
                string endpoint = IsPlaying ? "pause" : "play";
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/player/{endpoint}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    IsPlaying = !IsPlaying;
                    PlaybackStateChanged?.Invoke(CurrentState);
                    TriggerFastStateRefresh();
                    return true;
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        _systemControl.PlayPause();
        IsPlaying = !IsPlaying;
        PlaybackStateChanged?.Invoke(CurrentState);
        return true;
    }

    public async Task<bool> NextTrackAsync(CancellationToken ct = default)
    {
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (hasAuth)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBaseUrl}/me/player/next");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    TriggerFastStateRefresh();
                    return true;
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        _systemControl.NextTrack();
        return true;
    }

    public async Task<bool> PreviousTrackAsync(CancellationToken ct = default)
    {
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (hasAuth)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBaseUrl}/me/player/previous");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    TriggerFastStateRefresh();
                    return true;
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        _systemControl.PreviousTrack();
        return true;
    }

    public static string NormalizeSpotifyUri(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string s = input.Trim();

        // Jeśli to już czysty URI Spotify (np. spotify:track:..., spotify:playlist:...)
        if (s.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
        {
            return s;
        }

        // Jeśli to link webowy z open.spotify.com
        if (Uri.TryCreate(s, UriKind.Absolute, out var uri) &&
            (uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.EndsWith(".spotify.com", StringComparison.OrdinalIgnoreCase)))
        {
            var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 0 && segments[0].StartsWith("intl-", StringComparison.OrdinalIgnoreCase)) segments = segments[1..];   // the page's language
            if (segments.Length >= 2)
            {
                string type = segments[0].ToLowerInvariant();
                string id = segments[1];
                return $"spotify:{type}:{id}";
            }
        }

        return s;
    }

    public async Task<bool> AddToQueueAsync(string trackUriOrUrl, CancellationToken ct = default)
    {
        string spotifyUri = NormalizeSpotifyUri(trackUriOrUrl);
        if (string.IsNullOrWhiteSpace(spotifyUri))
        {
            return false;
        }

        // Jeśli użytkownik wpisał sam identyfikator bez prefixu, domyślnie traktujemy jako track
        if (!spotifyUri.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
        {
            spotifyUri = $"spotify:track:{spotifyUri}";
        }

        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (!hasAuth)
        {
            return false;
        }

        try
        {
            string url = $"{ApiBaseUrl}/me/player/queue?uri={Uri.EscapeDataString(spotifyUri)}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                TriggerFastStateRefresh();
                return true;
            }

            Debug.WriteLine($"[SpotifyService] AddToQueueAsync HTTP {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync(ct)}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Failed: AddToQueueAsync: {ex.Message}");
        }

        return false;
    }

    public async Task<bool> PlayUriAsync(string uriOrUrl, CancellationToken ct = default)
    {
        string spotifyUri = NormalizeSpotifyUri(uriOrUrl);
        if (string.IsNullOrWhiteSpace(spotifyUri))
        {
            return await PlayPauseAsync(ct);
        }

        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (hasAuth)
        {
            try
            {
                string jsonBody;
                if (spotifyUri.StartsWith("spotify:track:", StringComparison.OrdinalIgnoreCase) ||
                    spotifyUri.StartsWith("spotify:episode:", StringComparison.OrdinalIgnoreCase))
                {
                    jsonBody = JsonSerializer.Serialize(new { uris = new[] { spotifyUri } });
                }
                else
                {
                    jsonBody = JsonSerializer.Serialize(new { context_uri = spotifyUri });
                }

                using var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/player/play");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                using var resp = await _httpClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    IsPlaying = true;
                    PlaybackStateChanged?.Invoke(CurrentState);
                    TriggerFastStateRefresh();
                    return true;
                }

                Debug.WriteLine($"[SpotifyService] PlayUriAsync: the Web API answered {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync(ct)}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SpotifyService] Failed: PlayUriAsync Web API: {ex.Message}");
            }
        }

        // Dual-Layer Desktop Fallback:
        // Otwórz URI bezpośrednio przez system Windows (protokół spotify: otwiera aplikację desktopową)
        if (_settings.FallbackToDesktopHotkeys)
        {
            try
            {
                // OpenWebsite is for http(s) addresses only; anything but a spotify: address is never handed to Windows to run
                if (spotifyUri.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase)) _systemControl.LaunchProcess(spotifyUri);
                else if (spotifyUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) _systemControl.OpenWebsite(spotifyUri);
                else return false;
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SpotifyService] Failed: fallback PlayUri: {ex.Message}");
            }
        }

        return false;
    }

    public async Task<IReadOnlyList<SpotifyPlaylistItem>> GetUserPlaylistsAsync(CancellationToken ct = default)
    {
        bool hasAuth = await EnsureAccessTokenAsync(ct);
        if (!hasAuth)
        {
            return Array.Empty<SpotifyPlaylistItem>();
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBaseUrl}/me/playlists?limit=50");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);

            using var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return Array.Empty<SpotifyPlaylistItem>();
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<SpotifyPlaylistItem>();
            }

            var list = new List<SpotifyPlaylistItem>();
            foreach (var elem in items.EnumerateArray())
            {
                string id = elem.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "" : "";
                string name = elem.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? "" : "";
                string uri = elem.TryGetProperty("uri", out var uProp) ? uProp.GetString() ?? "" : "";
                int count = 0;
                // "items" since February 2026; "tracks" before that
                if ((elem.TryGetProperty("items", out var tr) || elem.TryGetProperty("tracks", out tr)) && tr.ValueKind == JsonValueKind.Object && tr.TryGetProperty("total", out var tot))
                {
                    count = tot.GetInt32();
                }

                string? imgUrl = null;
                if (elem.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array && imgs.GetArrayLength() > 0)
                {
                    imgUrl = imgs[0].GetProperty("url").GetString();
                }

                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                {
                    list.Add(new SpotifyPlaylistItem(id, name, uri, imgUrl, count));
                }
            }

            return list;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SpotifyService] Failed: GetUserPlaylistsAsync: {ex.Message}");
            return Array.Empty<SpotifyPlaylistItem>();
        }
    }

    private void TriggerFastStateRefresh()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400);
                await RefreshPlaybackStateAsync();
                await Task.Delay(1200);
                await RefreshPlaybackStateAsync();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        });
    }

    public void StartMonitoring()
    {
        lock (_lock)
        {
            if (_pollTimer != null) return;

            // One-shot timer, planned again after every poll: the wait depends on what Spotify just said (T-34 #3).
            _pollTimer = new Timer(async _ =>
            {
                if (_isPolling) return;
                _isPolling = true;
                try
                {
                    await RefreshPlaybackStateAsync();
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                finally
                {
                    _isPolling = false;
                }
                SchedulePoll();
            }, null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private void SchedulePoll()
    {
        lock (_lock)
        {
            if (_pollTimer == null) return;   // monitoring was stopped meanwhile
            try { _pollTimer.Change(NextPollDelay(), Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { /* stopped between the check and the call */ }
        }
    }

    public void StopMonitoring()
    {
        lock (_lock)
        {
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
    }

    private static string GenerateCodeVerifier()
    {
        byte[] bytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string GenerateCodeChallenge(string codeVerifier)
    {
        using var sha256 = SHA256.Create();
        byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(codeVerifier));
        return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public void Dispose()
    {
        StopMonitoring();
        _httpClient?.Dispose();
    }
}
