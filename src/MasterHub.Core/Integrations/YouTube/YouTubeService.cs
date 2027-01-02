using MasterHub.Core.Localization;
using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.YouTube;

/// <summary>
/// Implementacja serwisu YouTube Live (Etap 4.9).
/// Obsługuje oficjalne YouTube Data API v3 (videos?part=liveStreamingDetails,snippet,statistics oraz search?eventType=live)
/// oraz bezkluczowy tryb publiczny (odczyt metadanych ytInitialPlayerResponse ze strony transmisji).
/// </summary>
public sealed class YouTubeService : IYouTubeService
{
    private const string YouTubeApiBaseUrl = "https://www.googleapis.com/youtube/v3";

    private readonly HttpClient _httpClient;
    private readonly bool _disposeHttpClient;
    private readonly object _syncLock = new();
    // Cache ograniczajacy zuzycie dziennego limitu YouTube Data API (10 000 jednostek): search kosztuje 100 jednostek,
    // a poprzednio KAZDE odpytanie (domyslnie co 30 s) robilo channels + search + videos = ~102 jednostki.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Id, string Title)> _channelCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _liveVideoByChannel = new(StringComparer.Ordinal);

    private CancellationTokenSource? _pollingCts;
    private Task? _pollingTask;
    private bool _disposed;

    private bool _isLive;
    private int _concurrentViewers;
    private int _likeCount;
    private string _streamTitle = string.Empty;
    private string _channelTitle = string.Empty;
    private string _targetIdentifier = string.Empty;
    private string _apiKey = string.Empty;
    private YouTubeStreamStatus? _lastStatus;

    public bool IsLive => _isLive;
    public int ConcurrentViewers => _concurrentViewers;
    public int LikeCount => _likeCount;
    public string StreamTitle => _streamTitle;
    public string ChannelTitle => _channelTitle;
    public string TargetIdentifier => _targetIdentifier;
    public string ApiKey => _apiKey;
    public bool IsPolling => _pollingCts != null && !_pollingCts.IsCancellationRequested;
    public YouTubeStreamStatus? LastStatus => _lastStatus;

    public event Action<YouTubeStreamStatus>? StatusUpdated;
    public event Action<bool>? LiveStateChanged;
    public event Action<string>? LogMessage;

    public YouTubeService(HttpMessageHandler? httpMessageHandler = null)
    {
        if (httpMessageHandler != null)
        {
            _httpClient = new HttpClient(httpMessageHandler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _disposeHttpClient = true;
        }
        else
        {
            // No cookies: with them YouTube sends a new visitor from the EU to its consent page instead of the channel.
            _httpClient = new HttpClient(new HttpClientHandler { UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _disposeHttpClient = true;
        }

        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MasterHub/1.0");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept-Language",
            "pl-PL,pl;q=0.9,en-US;q=0.8,en;q=0.7");
    }

    public void Configure(string? channelOrVideoId, string? apiKey = null)
    {
        _targetIdentifier = (channelOrVideoId ?? string.Empty).Trim();
        if (apiKey != null)
        {
            _apiKey = apiKey.Trim();
        }
    }

    private Task<YouTubeStreamStatus> ReadStatusAsync(string target, string apiKey, CancellationToken ct)
    {
        var parsed = ParseTargetIdentifier(target);
        return string.IsNullOrWhiteSpace(apiKey) ? FetchViaPublicPageAsync(parsed, ct) : FetchViaDataApiV3Async(parsed, apiKey, ct);
    }

    /// <summary>Leaves the state of the service alone: the keys that show it may follow another channel.</summary>
    public async Task<MasterHub.Core.Integrations.StreamAudience?> GetAudienceAsync(string channel, CancellationToken cancellationToken = default)
    {
        string target = string.IsNullOrWhiteSpace(channel) ? _targetIdentifier : channel.Trim();
        if (target.Length == 0) return null;
        var status = await ReadStatusAsync(target, _apiKey, cancellationToken).ConfigureAwait(false);
        return status.Success && (!status.IsLive || status.ViewersKnown) ? new(status.IsLive, status.ConcurrentViewers) : null;   // the owner of a stream can hide the number
    }

    public async Task<YouTubeStreamStatus> FetchStreamStatusAsync(
        string? channelOrVideoId = null,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        string rawTarget = !string.IsNullOrWhiteSpace(channelOrVideoId)
            ? channelOrVideoId.Trim()
            : _targetIdentifier;

        string effectiveApiKey = apiKey != null
            ? apiKey.Trim()
            : _apiKey;

        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            var emptyResult = new YouTubeStreamStatus(
                Success: false,
                IsLive: false,
                ConcurrentViewers: 0,
                LikeCount: 0,
                StreamTitle: string.Empty,
                ChannelTitle: string.Empty,
                VideoId: null,
                ErrorMessage: ServiceText.Of("YouTubeNoTarget"));
            ApplyStatus(emptyResult);
            return emptyResult;
        }

        try
        {
            var status = await ReadStatusAsync(rawTarget, effectiveApiKey, cancellationToken).ConfigureAwait(false);
            ApplyStatus(status);
            return status;
        }
        catch (OperationCanceledException)
        {
            var cancelled = new YouTubeStreamStatus(
                Success: false,
                IsLive: _isLive,
                ConcurrentViewers: _concurrentViewers,
                LikeCount: _likeCount,
                StreamTitle: _streamTitle,
                ChannelTitle: _channelTitle,
                VideoId: _lastStatus?.VideoId,
                ErrorMessage: ServiceText.Of("YouTubeCancelled"));
            return cancelled;
        }
        catch (Exception ex)
        {
            string err = ServiceText.Of("YouTubeError", ex.Message);
            LogMessage?.Invoke($"[YOUTUBE] ⚠️ {err}");
            var failResult = new YouTubeStreamStatus(
                Success: false,
                IsLive: false,
                ConcurrentViewers: 0,
                LikeCount: 0,
                StreamTitle: string.Empty,
                ChannelTitle: string.Empty,
                VideoId: null,
                ErrorMessage: err);
            ApplyStatus(failResult);
            return failResult;
        }
    }

    /// <summary>
    /// Szuka trwajacej transmisji wsrod 3 ostatnich uploadow kanalu (playlist "UU..." = 1 j. + videos = 1 j.).
    /// Gdy playlista jest niedostepna, spada do drogiego search?eventType=live (100 j.).
    /// </summary>
    private async Task<string?> FindLiveVideoViaUploadsAsync(string channelId, string apiKey, CancellationToken ct)
    {
        if (channelId.Length > 2 && channelId.StartsWith("UC", StringComparison.Ordinal))
        {
            string playlistId = "UU" + channelId[2..];
            string plUrl = $"{YouTubeApiBaseUrl}/playlistItems?part=contentDetails&playlistId={Uri.EscapeDataString(playlistId)}&maxResults=3&key={Uri.EscapeDataString(apiKey)}";
            using var plResp = await _httpClient.GetAsync(plUrl, ct).ConfigureAwait(false);
            if (plResp.IsSuccessStatusCode)
            {
                using var plDoc = JsonDocument.Parse(await plResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                var ids = new List<string>();
                if (plDoc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in items.EnumerateArray())
                    {
                        if (it.TryGetProperty("contentDetails", out var cd) && cd.TryGetProperty("videoId", out var v) && v.ValueKind == JsonValueKind.String)
                            ids.Add(v.GetString()!);
                    }
                }
                if (ids.Count == 0) return null;

                string vidUrl = $"{YouTubeApiBaseUrl}/videos?part=snippet&id={Uri.EscapeDataString(string.Join(",", ids))}&key={Uri.EscapeDataString(apiKey)}";
                using var vResp = await _httpClient.GetAsync(vidUrl, ct).ConfigureAwait(false);
                if (vResp.IsSuccessStatusCode)
                {
                    using var vDoc = JsonDocument.Parse(await vResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (vDoc.RootElement.TryGetProperty("items", out var vItems) && vItems.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var vi in vItems.EnumerateArray())
                        {
                            if (vi.TryGetProperty("snippet", out var sn) &&
                                sn.TryGetProperty("liveBroadcastContent", out var lbc) &&
                                string.Equals(lbc.GetString(), "live", StringComparison.OrdinalIgnoreCase) &&
                                vi.TryGetProperty("id", out var idp) && idp.ValueKind == JsonValueKind.String)
                            {
                                return idp.GetString();
                            }
                        }
                    }
                    return null;
                }
            }
        }

        // Fallback: oficjalne wyszukiwanie transmisji na zywo (100 jednostek limitu)
        string searchUrl = $"{YouTubeApiBaseUrl}/search?part=id&channelId={Uri.EscapeDataString(channelId)}&eventType=live&type=video&maxResults=1&key={Uri.EscapeDataString(apiKey)}";
        using var sResp = await _httpClient.GetAsync(searchUrl, ct).ConfigureAwait(false);
        string sBody = await sResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!sResp.IsSuccessStatusCode)
        {
            // np. przekroczony dzienny limit (quotaExceeded) - blad ma byc widoczny, a nie udawac "offline"
            throw new InvalidOperationException(ExtractApiErrorMessage(sBody, (int)sResp.StatusCode));
        }
        using var sDoc = JsonDocument.Parse(sBody);
        if (sDoc.RootElement.TryGetProperty("items", out var sItems) && sItems.ValueKind == JsonValueKind.Array && sItems.GetArrayLength() > 0 &&
            sItems[0].TryGetProperty("id", out var sid) && sid.TryGetProperty("videoId", out var svid) && svid.ValueKind == JsonValueKind.String)
        {
            return svid.GetString();
        }
        return null;
    }

    private async Task<YouTubeStreamStatus> FetchViaDataApiV3Async(
        (string Identifier, bool IsChannelId, bool IsHandle, bool IsVideoId) target,
        string apiKey,
        CancellationToken cancellationToken)
    {
        string? videoId = null;
        string resolvedChannelTitle = string.Empty;
        string? channelIdForCache = null;

        if (target.IsVideoId)
        {
            videoId = target.Identifier;
        }
        else
        {
            string? channelId = target.IsChannelId ? target.Identifier : null;
            if (!target.IsChannelId && _channelCache.TryGetValue(target.Identifier, out var cachedChannel))
            {
                channelId = cachedChannel.Id;
                resolvedChannelTitle = cachedChannel.Title;
            }

            if (string.IsNullOrWhiteSpace(channelId) && (target.IsHandle || (!target.IsChannelId && !target.IsVideoId)))
            {
                string handleParam = target.Identifier.TrimStart('@');
                string channelUrl = $"{YouTubeApiBaseUrl}/channels?part=id,snippet&forHandle={Uri.EscapeDataString(handleParam)}&key={Uri.EscapeDataString(apiKey)}";

                using var chResp = await _httpClient.GetAsync(channelUrl, cancellationToken).ConfigureAwait(false);
                string chBody = await chResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                if (!chResp.IsSuccessStatusCode)
                {
                    string apiErr = ExtractApiErrorMessage(chBody, (int)chResp.StatusCode);
                    return new YouTubeStreamStatus(false, false, 0, 0, string.Empty, string.Empty, null, apiErr);
                }

                using var chDoc = JsonDocument.Parse(chBody);
                if (chDoc.RootElement.TryGetProperty("items", out var chItems) &&
                    chItems.ValueKind == JsonValueKind.Array &&
                    chItems.GetArrayLength() > 0)
                {
                    var firstCh = chItems[0];
                    if (firstCh.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                    {
                        channelId = idProp.GetString();
                    }
                    if (firstCh.TryGetProperty("snippet", out var snip) &&
                        snip.TryGetProperty("title", out var chTitleProp) &&
                        chTitleProp.ValueKind == JsonValueKind.String)
                    {
                        resolvedChannelTitle = chTitleProp.GetString() ?? string.Empty;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(channelId) && !target.IsChannelId)
            {
                _channelCache[target.Identifier] = (channelId, resolvedChannelTitle);
            }

            if (string.IsNullOrWhiteSpace(channelId))
            {
                return new YouTubeStreamStatus(
                    Success: false,
                    IsLive: false,
                    ConcurrentViewers: 0,
                    LikeCount: 0,
                    StreamTitle: string.Empty,
                    ChannelTitle: string.Empty,
                    VideoId: null,
                    ErrorMessage: ServiceText.Of("YouTubeNoChannel", target.Identifier));
            }

            channelIdForCache = channelId;

            // 1) znany trwajacy live: odswiezamy tylko videos (1 jednostka)
            if (_liveVideoByChannel.TryGetValue(channelId!, out var knownLive))
            {
                videoId = knownLive;
            }
            else
            {
                // 2) playlistItems uploadow kanalu (1 j.) + videos (1 j.) zamiast search (100 j.)
                videoId = await FindLiveVideoViaUploadsAsync(channelId!, apiKey, cancellationToken).ConfigureAwait(false);
            }


            if (string.IsNullOrWhiteSpace(videoId))
            {
                // Kanał istnieje, ale aktualnie nie prowadzi transmisji na żywo (OFFLINE)
                return new YouTubeStreamStatus(
                    Success: true,
                    IsLive: false,
                    ConcurrentViewers: 0,
                    LikeCount: 0,
                    StreamTitle: string.Empty,
                    ChannelTitle: resolvedChannelTitle,
                    VideoId: null,
                    ErrorMessage: null);
            }
        }

        string videosUrl = $"{YouTubeApiBaseUrl}/videos?part=liveStreamingDetails,snippet,statistics&id={Uri.EscapeDataString(videoId!)}&key={Uri.EscapeDataString(apiKey)}";
        using var vidResp = await _httpClient.GetAsync(videosUrl, cancellationToken).ConfigureAwait(false);
        string vidBody = await vidResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!vidResp.IsSuccessStatusCode)
        {
            string apiErr = ExtractApiErrorMessage(vidBody, (int)vidResp.StatusCode);
            return new YouTubeStreamStatus(false, false, 0, 0, string.Empty, resolvedChannelTitle, videoId, apiErr);
        }

        using var vidDoc = JsonDocument.Parse(vidBody);
        if (!vidDoc.RootElement.TryGetProperty("items", out var vidItems) ||
            vidItems.ValueKind != JsonValueKind.Array ||
            vidItems.GetArrayLength() == 0)
        {
            return new YouTubeStreamStatus(
                Success: true,
                IsLive: false,
                ConcurrentViewers: 0,
                LikeCount: 0,
                StreamTitle: string.Empty,
                ChannelTitle: resolvedChannelTitle,
                VideoId: videoId,
                ErrorMessage: null);
        }

        var item = vidItems[0];
        string streamTitle = string.Empty;
        string channelTitle = resolvedChannelTitle;
        string liveBroadcastContent = "none";

        if (item.TryGetProperty("snippet", out var snippet) && snippet.ValueKind == JsonValueKind.Object)
        {
            if (snippet.TryGetProperty("title", out var tProp) && tProp.ValueKind == JsonValueKind.String)
            {
                streamTitle = tProp.GetString() ?? string.Empty;
            }
            if (snippet.TryGetProperty("channelTitle", out var cProp) && cProp.ValueKind == JsonValueKind.String)
            {
                channelTitle = cProp.GetString() ?? channelTitle;
            }
            if (snippet.TryGetProperty("liveBroadcastContent", out var lbcProp) && lbcProp.ValueKind == JsonValueKind.String)
            {
                liveBroadcastContent = lbcProp.GetString() ?? "none";
            }
        }

        int concurrentViewers = 0;
        bool hasActualStart = false;
        bool hasActualEnd = false;
        bool hasConcurrentViewersField = false;

        if (item.TryGetProperty("liveStreamingDetails", out var liveDetails) && liveDetails.ValueKind == JsonValueKind.Object)
        {
            if (liveDetails.TryGetProperty("concurrentViewers", out var cvProp))
            {
                hasConcurrentViewersField = true;
                if (cvProp.ValueKind == JsonValueKind.String && int.TryParse(cvProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCv))
                {
                    concurrentViewers = Math.Max(0, parsedCv);
                }
                else if (cvProp.ValueKind == JsonValueKind.Number && cvProp.TryGetInt32(out int numCv))
                {
                    concurrentViewers = Math.Max(0, numCv);
                }
            }

            if (liveDetails.TryGetProperty("actualStartTime", out var startProp) &&
                startProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(startProp.GetString()))
            {
                hasActualStart = true;
            }

            if (liveDetails.TryGetProperty("actualEndTime", out var endProp) &&
                endProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(endProp.GetString()))
            {
                hasActualEnd = true;
            }
        }

        int likeCount = 0;
        if (item.TryGetProperty("statistics", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            if (stats.TryGetProperty("likeCount", out var lcProp))
            {
                if (lcProp.ValueKind == JsonValueKind.String && int.TryParse(lcProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLikes))
                {
                    likeCount = Math.Max(0, parsedLikes);
                }
                else if (lcProp.ValueKind == JsonValueKind.Number && lcProp.TryGetInt32(out int numLikes))
                {
                    likeCount = Math.Max(0, numLikes);
                }
            }
        }

        bool isLive = !hasActualEnd && (
            string.Equals(liveBroadcastContent, "live", StringComparison.OrdinalIgnoreCase) ||
            hasConcurrentViewersField ||
            hasActualStart);

        if (!isLive)
        {
            concurrentViewers = 0;
        }

        if (!string.IsNullOrWhiteSpace(channelIdForCache))
        {
            if (isLive) _liveVideoByChannel[channelIdForCache] = videoId!;
            else _liveVideoByChannel.TryRemove(channelIdForCache, out _);
        }

        return new YouTubeStreamStatus(
            Success: true,
            IsLive: isLive,
            ConcurrentViewers: concurrentViewers,
            LikeCount: likeCount,
            StreamTitle: streamTitle,
            ChannelTitle: channelTitle,
            VideoId: videoId,
            ErrorMessage: null,
            ViewersKnown: hasConcurrentViewersField);
    }

    private async Task<YouTubeStreamStatus> FetchViaPublicPageAsync(
        (string Identifier, bool IsChannelId, bool IsHandle, bool IsVideoId) target,
        CancellationToken cancellationToken)
    {
        string url;
        if (target.IsChannelId)
        {
            url = $"https://www.youtube.com/channel/{Uri.EscapeDataString(target.Identifier)}/live";
        }
        else if (target.IsHandle)
        {
            string handle = target.Identifier.StartsWith('@') ? target.Identifier : "@" + target.Identifier;
            url = $"https://www.youtube.com/{handle}/live";
        }
        else
        {
            url = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(target.Identifier)}";
        }

        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
        bool consentPage = response.RequestMessage?.RequestUri?.Host.StartsWith("consent.", StringComparison.OrdinalIgnoreCase) == true;
        if (!response.IsSuccessStatusCode || consentPage)
        {
            return new YouTubeStreamStatus(
                Success: false,
                IsLive: false,
                ConcurrentViewers: 0,
                LikeCount: 0,
                StreamTitle: string.Empty,
                ChannelTitle: string.Empty,
                VideoId: target.IsVideoId ? target.Identifier : null,
                ErrorMessage: consentPage ? ServiceText.Of("YouTubeConsent") : ServiceText.Of("YouTubeStatus", (int)response.StatusCode));
        }

        string html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        bool isLive = Regex.IsMatch(html, @"""isLive""\s*:\s*true", RegexOptions.CultureInvariant) ||
                      Regex.IsMatch(html, @"""isLiveNow""\s*:\s*true", RegexOptions.CultureInvariant);

        int viewers = 0;
        // On a live page "originalViewCount" is the number watching now; "viewCount" counts every view the stream ever had.
        var concurrentMatch = Regex.Match(html, @"""concurrentViewers""\s*:\s*""?(\d+)""?", RegexOptions.CultureInvariant);
        if (!concurrentMatch.Success) concurrentMatch = Regex.Match(html, @"""originalViewCount""\s*:\s*""(\d+)""", RegexOptions.CultureInvariant);
        bool viewersKnown = false;
        if (isLive && concurrentMatch.Success && int.TryParse(concurrentMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cv))
        {
            viewers = cv;
            viewersKnown = true;
        }

        string? videoId = target.IsVideoId ? target.Identifier : null;
        var videoIdMatch = Regex.Match(html, @"""videoDetails""\s*:\s*\{[^}]*""videoId""\s*:\s*""([a-zA-Z0-9_-]{11})""", RegexOptions.CultureInvariant);
        if (videoIdMatch.Success)
        {
            videoId = videoIdMatch.Groups[1].Value;
        }

        string title = string.Empty;
        var titleMatch = Regex.Match(html, @"""videoDetails""\s*:\s*\{[^}]*""title""\s*:\s*""([^""\\]*(?:\\.[^""\\]*)*)""", RegexOptions.CultureInvariant);
        if (titleMatch.Success)
        {
            title = Regex.Unescape(titleMatch.Groups[1].Value);
        }

        string author = string.Empty;
        var authorMatch = Regex.Match(html, @"""videoDetails""\s*:\s*\{[^}]*""author""\s*:\s*""([^""\\]*(?:\\.[^""\\]*)*)""", RegexOptions.CultureInvariant);
        if (authorMatch.Success)
        {
            author = Regex.Unescape(authorMatch.Groups[1].Value);
        }

        return new YouTubeStreamStatus(
            Success: true,
            IsLive: isLive,
            ConcurrentViewers: viewers,
            LikeCount: 0,
            StreamTitle: title,
            ChannelTitle: author,
            VideoId: videoId,
            ErrorMessage: null,
            ViewersKnown: viewersKnown);
    }

    private void ApplyStatus(YouTubeStreamStatus status)
    {
        bool previousLive = _isLive;
        bool liveChanged = false;

        lock (_syncLock)
        {
            _lastStatus = status;
            if (status.Success)
            {
                liveChanged = (_isLive != status.IsLive);
                _isLive = status.IsLive;
                _concurrentViewers = status.IsLive ? Math.Max(0, status.ConcurrentViewers) : 0;
                _likeCount = Math.Max(0, status.LikeCount);
                _streamTitle = status.StreamTitle ?? string.Empty;
                _channelTitle = status.ChannelTitle ?? string.Empty;
            }
            else
            {
                liveChanged = _isLive;
                _isLive = false;
                _concurrentViewers = 0;
            }
        }

        if (liveChanged)
        {
            LiveStateChanged?.Invoke(_isLive);
            if (_isLive)
            {
                LogMessage?.Invoke($"[YOUTUBE] 🔴 LIVE now. Viewers: {_concurrentViewers} ({_channelTitle})");
            }
            else if (previousLive)
            {
                LogMessage?.Invoke("[YOUTUBE] ⚫ The YouTube stream ended (OFFLINE).");
            }
        }

        StatusUpdated?.Invoke(status);
    }

    public void StartPolling(int intervalSeconds = 30)
    {
        StopPolling();

        int clampedSeconds = Math.Clamp(intervalSeconds, 5, 3600);
        var cts = new CancellationTokenSource();
        _pollingCts = cts;

        _pollingTask = Task.Run(async () =>
        {
            try
            {
                await FetchStreamStatusAsync(cancellationToken: cts.Token).ConfigureAwait(false);

                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(clampedSeconds));
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    await FetchStreamStatusAsync(cancellationToken: cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Normalne zatrzymanie pętli odpytywania
            }
        }, cts.Token);
    }

    public void StopPolling()
    {
        var cts = Interlocked.Exchange(ref _pollingCts, null);
        if (cts != null)
        {
            try
            {
                cts.Cancel();
                cts.Dispose();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
        _pollingTask = null;
    }

    /// <summary>
    /// Rozpoznaje czy podany ciąg wejściowy to pełny adres URL YouTube, ID kanału (UC...), @handle czy 11-znakowe ID wideo.
    /// </summary>
    public static (string Identifier, bool IsChannelId, bool IsHandle, bool IsVideoId) ParseTargetIdentifier(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return (string.Empty, false, false, false);
        }

        string input = rawInput.Trim();

        // 1. Sprawdź czy to pełny URL YouTube
        if (input.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            // watch?v=VIDEO_ID
            var watchMatch = Regex.Match(input, @"[?&]v=([a-zA-Z0-9_-]{11})", RegexOptions.CultureInvariant);
            if (watchMatch.Success)
            {
                return (watchMatch.Groups[1].Value, false, false, true);
            }

            // youtu.be/VIDEO_ID lub youtube.com/live/VIDEO_ID lub youtube.com/embed/VIDEO_ID
            var shortMatch = Regex.Match(input, @"(?:youtu\.be/|youtube\.com/(?:live|embed|v)/)([a-zA-Z0-9_-]{11})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (shortMatch.Success)
            {
                return (shortMatch.Groups[1].Value, false, false, true);
            }

            // youtube.com/channel/UC...
            var channelMatch = Regex.Match(input, @"youtube\.com/channel/(UC[a-zA-Z0-9_-]{20,28})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (channelMatch.Success)
            {
                return (channelMatch.Groups[1].Value, true, false, false);
            }

            // youtube.com/@Handle
            var handleMatch = Regex.Match(input, @"youtube\.com/@([a-zA-Z0-9_.-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (handleMatch.Success)
            {
                return ("@" + handleMatch.Groups[1].Value, false, true, false);
            }
        }

        // 2. Sprawdź czy to @handle
        if (input.StartsWith('@'))
        {
            return (input, false, true, false);
        }

        // 3. Sprawdź czy to Channel ID zaczynający się od UC (24 znaki standardowo)
        if (input.StartsWith("UC", StringComparison.Ordinal) && input.Length >= 22 && input.Length <= 30)
        {
            return (input, true, false, false);
        }

        // 4. Sprawdź czy to dokładnie 11-znakowe Video ID
        if (input.Length == 11 && Regex.IsMatch(input, @"^[a-zA-Z0-9_-]{11}$", RegexOptions.CultureInvariant))
        {
            return (input, false, false, true);
        }

        // 5. W przeciwnym razie traktuj jako @handle / nazwę kanału
        return (input, false, true, false);
    }

    /// <summary>
    /// Formatuje liczbę widzów do zwięzłej postaci na ekran LCD 72x72 (np. "840", "1.4K", "25.8K", "1.2M").
    /// </summary>
    public static string FormatViewerCount(int viewers)
    {
        if (viewers < 0) viewers = 0;
        if (viewers >= 1_000_000)
        {
            return (viewers / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M";
        }
        if (viewers >= 10_000)
        {
            return (viewers / 1_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "K";
        }
        if (viewers >= 1_000)
        {
            return (viewers / 1_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "K";
        }
        return viewers.ToString(CultureInfo.InvariantCulture);
    }

    private static string ExtractApiErrorMessage(string responseBody, int statusCode)
    {
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("error", out var errObj) &&
                    errObj.ValueKind == JsonValueKind.Object &&
                    errObj.TryGetProperty("message", out var msgProp) &&
                    msgProp.ValueKind == JsonValueKind.String)
                {
                    return $"YouTube API ({statusCode}): {msgProp.GetString()}";
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
        return ServiceText.Of("YouTubeHttp", statusCode);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopPolling();
        if (_disposeHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
