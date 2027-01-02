using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Kick;

/// <summary>Stream title, category and ad breaks through the public Kick API. They act on the account that is signed in.</summary>
public sealed partial class KickService
{
    private const string Api = "https://api.kick.com/public/";

    public async Task<ActionResult> SetStreamTitleAsync(string title, CancellationToken cancellationToken = default)
    {
        title = (title ?? "").Trim();
        if (title.Length == 0) return Failed("KickNoText");
        return await PatchChannelAsync("stream_title", title, cancellationToken);
    }

    public async Task<ActionResult> SetStreamCategoryAsync(string category, CancellationToken cancellationToken = default)
    {
        category = (category ?? "").Trim();
        if (category.Length == 0) return Failed("KickNoText");

        long? id = null;
        // the first asks for the name itself, the second (an older call) searches, so part of a name is enough too
        foreach (string path in new[] { "v2/categories?limit=100&name=", "v1/categories?q=" })
        {
            var (status, found) = await CallAsync(HttpMethod.Get, path + Uri.EscapeDataString(category), null, cancellationToken);
            if (status is null or HttpStatusCode.Unauthorized) return Answer(status, found);
            id = CategoryId(found, category);
            if (id != null) break;
        }

        return id == null ? Failed("KickNoCategory", category) : await PatchChannelAsync("category_id", id.Value, cancellationToken);
    }

    private StreamCountdown? _ad;

    /// <summary>The time, replaceable for tests.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public StreamCountdown? Ad => _ad?.IfRunning(Now());

    public event Action? AdStarted;

    public async Task<ActionResult> RunAdBreakAsync(int seconds = 30, CancellationToken cancellationToken = default)
    {
        seconds = Math.Clamp(seconds, 7, 90);
        var result = await RequestAdBreakAsync(seconds, cancellationToken);
        if (result.IsFailure) return result;

        _ad = new StreamCountdown(Now().AddSeconds(seconds), seconds);
        AdStarted?.Invoke();
        return result;
    }

    private async Task<ActionResult> RequestAdBreakAsync(int seconds, CancellationToken cancellationToken)
    {
        var (status, answer) = await CallAsync(HttpMethod.Post, "v1/ads/ad-break",
            new Dictionary<string, object> { ["id"] = Guid.NewGuid(), ["break_duration_seconds"] = seconds }, cancellationToken);

        string why = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("data", out var data) &&
                     data.ValueKind == JsonValueKind.String ? data.GetString() ?? "" : "";
        return why switch
        {
            "CHANNEL_IS_NOT_LIVE" => Failed("KickAdNotLive"),
            "CHANNEL_NOT_OPTED_IN" => Failed("KickAdNotOptedIn"),
            "ADS_BLOCKED" or "ADS_RESTRICTED" => Failed("KickAdBlocked"),
            "AD_BREAK_ACTIVE" => Failed("KickAdRunning"),
            "MAX_AD_BREAKS_REACHED" => Failed("KickAdLimit"),
            "AUTO_ADS_ACTIVE" => Failed("KickAdAutomatic"),
            _ => Answer(status, answer)
        };
    }

    public async Task<StreamAudience?> GetAudienceAsync(string channel, CancellationToken cancellationToken = default)
    {
        channel = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (channel.Length == 0) channel = ChannelName ?? "";
        string path = channel.Length > 0 ? "v1/channels?slug=" + Uri.EscapeDataString(channel) : "v1/channels";

        var (_, answer) = await CallAsync(HttpMethod.Get, path, null, cancellationToken);
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0 ||
            !data[0].TryGetProperty("stream", out var stream) || stream.ValueKind != JsonValueKind.Object) return null;   // also: no such channel

        bool live = stream.TryGetProperty("is_live", out var on) && on.ValueKind == JsonValueKind.True;
        return new StreamAudience(live, live && stream.TryGetProperty("viewer_count", out var count) && count.TryGetInt32(out int viewers) ? viewers : 0);
    }

    private async Task<ActionResult> PatchChannelAsync(string field, object value, CancellationToken ct)
    {
        var (status, answer) = await CallAsync(HttpMethod.Patch, "v1/channels", new Dictionary<string, object> { [field] = value }, ct);
        return Answer(status, answer);
    }

    /// <summary>The category of that very name, or else the first one found.</summary>
    private static long? CategoryId(JsonElement found, string name)
    {
        if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;

        long? first = null;
        foreach (var category in data.EnumerateArray())
        {
            if (!category.TryGetProperty("id", out var value) || !value.TryGetInt64(out long id)) continue;
            if (category.TryGetProperty("name", out var n) && string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase)) return id;
            first ??= id;
        }
        return first;
    }

    /// <summary>One call with the token; no status when there is no token or nothing answered.</summary>
    private async Task<(HttpStatusCode? Status, JsonElement Answer)> CallAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (Token is not { Length: > 0 } token) return (null, default);
        try
        {
            using var request = new HttpRequestMessage(method, Api + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            string text = await response.Content.ReadAsStringAsync(ct);
            return (response.StatusCode, Read(text));
        }
        catch (Exception ex) when (ex is HttpRequestException or FormatException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            AppLog.Ignored(ex);
            return (null, default);
        }
    }

    private static JsonElement Read(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return default;   // 204 has no body
        try
        {
            using var json = JsonDocument.Parse(text);
            return json.RootElement.Clone();
        }
        catch (JsonException) { return default; }   // an error page in front of the API
    }

    private ActionResult Answer(HttpStatusCode? status, JsonElement answer) => status switch
    {
        null => Failed(string.IsNullOrEmpty(Token) ? "KickSignIn" : "KickNoAnswer"),
        HttpStatusCode.Unauthorized => Failed("KickSignInAgain"),
        HttpStatusCode.Forbidden => Failed("KickNotAllowed"),
        >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices => ActionResult.Ok,
        _ => Failed("KickHttp", (int)status)
    };

    private static ActionResult Failed(string text, params object?[] args) => ActionResult.Failed(ServiceText.Of(text, args));
}
