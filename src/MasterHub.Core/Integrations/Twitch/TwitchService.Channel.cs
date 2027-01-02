using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Shield Mode, stream title and category through Helix (T-34 #21).</summary>
public sealed partial class TwitchService
{
    private const string Helix = "https://api.twitch.tv/helix/";

    /// <summary>The answer of a Helix call, or <c>null</c> when it was refused or did not arrive.</summary>
    private async Task<JsonDocument?> HelixAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken ct) =>
        (await HelixCallAsync(method, pathAndQuery, body, ct)).Answer;

    /// <summary>The same with the status, for calls where the reason of a refusal matters; no status when nothing answered. <c>Error</c> is the text of a refusal.</summary>
    private async Task<(HttpStatusCode? Status, JsonDocument? Answer, string Error)> HelixCallAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, Helix + pathAndQuery);
            request.Headers.TryAddWithoutValidation("Client-Id", _cachedClientId);
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_cachedToken}");
            if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            string text = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) return (response.StatusCode, null, text);
            return (response.StatusCode, JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text), "");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return (null, null, "");
        }
    }

    private static JsonElement? FirstOfData(JsonDocument? document) =>
        document != null && document.RootElement.TryGetProperty("data", out var data) &&
        data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0 ? data[0] : null;

    public async Task<bool?> ToggleShieldModeAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnsureHelixCredentialsAsync(cancellationToken)) return null;
        string path = $"moderation/shield_mode?broadcaster_id={Uri.EscapeDataString(_cachedBroadcasterId!)}" +
                      $"&moderator_id={Uri.EscapeDataString(_cachedUserId ?? _cachedBroadcasterId!)}";

        using var current = await HelixAsync(HttpMethod.Get, path, null, cancellationToken);
        if (FirstOfData(current) is not { } state || !state.TryGetProperty("is_active", out var active)) return null;

        bool wanted = !active.GetBoolean();
        using var changed = await HelixAsync(HttpMethod.Put, path, new Dictionary<string, object> { ["is_active"] = wanted }, cancellationToken);
        return changed == null ? null : wanted;
    }

    public async Task<bool> SetStreamTitleAsync(string title, CancellationToken cancellationToken = default)
    {
        title = (title ?? "").Trim();
        if (title.Length == 0) return false;
        if (title.Length > 140) title = title[..140];
        return await PatchChannelAsync("title", title, cancellationToken);
    }

    public async Task<bool> SetStreamCategoryAsync(string category, CancellationToken cancellationToken = default)
    {
        category = (category ?? "").Trim();
        if (category.Length == 0 || !await EnsureHelixCredentialsAsync(cancellationToken)) return false;

        string? id = null;
        foreach (string path in new[] { "games?name=", "search/categories?first=1&query=" })
        {
            using var found = await HelixAsync(HttpMethod.Get, path + Uri.EscapeDataString(category), null, cancellationToken);
            if (FirstOfData(found) is { } game && game.TryGetProperty("id", out var value)) id = value.GetString();
            if (id != null) break;
        }

        return id != null && await PatchChannelAsync("game_id", id, cancellationToken);
    }

    public async Task<StreamAudience?> GetAudienceAsync(string channel, CancellationToken cancellationToken = default)
    {
        if (!await EnsureHelixCredentialsAsync(cancellationToken)) return null;

        channel = (channel ?? "").Trim().TrimStart('@', '#').ToLowerInvariant();
        string who = channel.Length > 0 ? $"user_login={Uri.EscapeDataString(channel)}" : $"user_id={Uri.EscapeDataString(_cachedBroadcasterId!)}";
        using var answer = await HelixAsync(HttpMethod.Get, "streams?" + who, null, cancellationToken);
        if (answer == null) return null;

        // a channel that is not live is left out of the list
        return FirstOfData(answer) is { } stream && stream.TryGetProperty("viewer_count", out var count) && count.TryGetInt32(out int viewers)
            ? new StreamAudience(true, viewers) : new StreamAudience(false, 0);
    }

    private async Task<bool> PatchChannelAsync(string field, string value, CancellationToken ct)
    {
        if (!await EnsureHelixCredentialsAsync(ct)) return false;
        using var changed = await HelixAsync(HttpMethod.Patch, $"channels?broadcaster_id={Uri.EscapeDataString(_cachedBroadcasterId!)}",
            new Dictionary<string, object> { [field] = value }, ct);
        return changed != null;
    }
}
