using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Raids and ad breaks through Helix. There is no way around it through the chat: Twitch takes no commands there any more except /me.</summary>
public sealed partial class TwitchService
{
    /// <summary>A raid goes by itself after this time, or earlier when the streamer presses "Raid now" on Twitch (which nobody tells us).</summary>
    public const int RaidWaitSeconds = 90;

    private StreamCountdown? _raid;
    private StreamCountdown? _ad;

    /// <summary>The time, replaceable for tests.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public string? LastRaidTargetChannel { get; private set; }
    public StreamCountdown? Raid => _raid?.IfRunning(Now());
    public StreamCountdown? Ad => _ad?.IfRunning(Now());

    public event Action<TwitchRaidResult>? RaidStarted;
    public event Action<bool>? RaidCancelled;
    public event Action<TwitchCommercialResult>? CommercialStarted;

    /// <summary>A channel the way Twitch writes it: "#Ann", "@ann" and "ann" are the same.</summary>
    public static string ChannelKey(string? channel) => (channel ?? "").Trim().TrimStart('#', '@').ToLowerInvariant();

    /// <inheritdoc />
    public async Task<TwitchRaidResult> StartRaidAsync(string targetChannel, CancellationToken cancellationToken = default)
    {
        string target = ChannelKey(targetChannel);
        string? problem = target.Length == 0 ? ServiceText.Of("RaidNoTarget") : await RequestRaidAsync(target, cancellationToken);
        if (problem == null)
        {
            LastRaidTargetChannel = target;
            _raid = new StreamCountdown(Now().AddSeconds(RaidWaitSeconds), RaidWaitSeconds);
        }

        var result = new TwitchRaidResult(problem == null, target.Length == 0 ? null : target, problem);
        RaidStarted?.Invoke(result);
        return result;
    }

    /// <summary>What went wrong, or <c>null</c> when Twitch took the raid.</summary>
    private async Task<string?> RequestRaidAsync(string target, CancellationToken ct)
    {
        const string scope = "channel:manage:raids";
        if (!await EnsureHelixCredentialsAsync(ct)) return ServiceText.Of("RaidNoRights");

        var (status, found, error) = await HelixCallAsync(HttpMethod.Get, "users?login=" + Uri.EscapeDataString(target), null, ct);
        string? id;
        using (found)
        {
            if (found == null) return Refusal(status, error, scope);
            if (FirstOfData(found) is not { } user || !user.TryGetProperty("id", out var value) || (id = value.GetString()) == null) return ServiceText.Of("RaidNoChannel", target);
        }
        if (id == _cachedBroadcasterId) return ServiceText.Of("RaidSelf");

        (status, var answer, error) = await HelixCallAsync(HttpMethod.Post,
            $"raids?from_broadcaster_id={Uri.EscapeDataString(_cachedBroadcasterId!)}&to_broadcaster_id={Uri.EscapeDataString(id)}", null, ct);
        using (answer) return answer == null ? Refusal(status, error, scope) : null;
    }

    /// <inheritdoc />
    public async Task<ActionResult> CancelRaidAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnsureHelixCredentialsAsync(cancellationToken)) return ActionResult.Failed(ServiceText.Of("RaidNoRights"));

        var (status, answer, error) = await HelixCallAsync(HttpMethod.Delete, "raids?broadcaster_id=" + Uri.EscapeDataString(_cachedBroadcasterId!), null, cancellationToken);
        using (answer)
        {
            bool gone = status == HttpStatusCode.NotFound;   // it went already, or somebody cancelled it on Twitch
            if (answer != null || gone) _raid = null;
            RaidCancelled?.Invoke(answer != null);
            return answer != null ? ActionResult.Ok
                : ActionResult.Failed(gone ? ServiceText.Of("RaidNothingToCancel") : Refusal(status, error, "channel:manage:raids"));
        }
    }

    /// <inheritdoc />
    public async Task<TwitchCommercialResult> StartCommercialAsync(int lengthSeconds = 30, CancellationToken cancellationToken = default)
    {
        int length = (Math.Clamp(lengthSeconds, 1, 180) + 29) / 30 * 30;   // Twitch takes steps of 30 seconds
        var result = await RequestAdAsync(length, cancellationToken);
        if (result is { Success: true, LengthSeconds: > 0 }) _ad = new StreamCountdown(Now().AddSeconds(result.LengthSeconds), result.LengthSeconds);
        CommercialStarted?.Invoke(result);
        return result;
    }

    private async Task<TwitchCommercialResult> RequestAdAsync(int length, CancellationToken ct)
    {
        if (!await EnsureHelixCredentialsAsync(ct)) return new TwitchCommercialResult(false, length, 0, ServiceText.Of("AdNoRights"));

        var body = new Dictionary<string, object> { ["broadcaster_id"] = _cachedBroadcasterId!, ["length"] = length };
        var (status, answer, error) = await HelixCallAsync(HttpMethod.Post, "channels/commercial", body, ct);
        using (answer)
        {
            if (answer == null) return new TwitchCommercialResult(false, length, 0, Refusal(status, error, "channel:edit:commercial"));

            int Number(string name, int otherwise) => FirstOfData(answer) is { } data && data.TryGetProperty(name, out var value) && value.TryGetInt32(out int number) ? number : otherwise;
            return new TwitchCommercialResult(true, Number("length", length), Number("retry_after", 0), null);   // Twitch may make it shorter
        }
    }

    private static string Refusal(HttpStatusCode? status, string error, string scope) =>
        status is { } code ? ExtractHelixErrorMessage(error, (int)code, scope) : ServiceText.Of("ServiceRefused");
}
