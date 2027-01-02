using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Spotify;

/// <summary>The volume of the device Spotify plays on (<c>PUT /me/player/volume</c>, Premium only).</summary>
public partial class SpotifyService
{
    private static readonly TimeSpan VolumeIsFresh = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestVolumeWait = TimeSpan.FromSeconds(5);

    private bool _volumeCanBeSet;
    private DateTime _volumeSeenUtc = DateTime.MinValue;
    private DateTime _volumeSetUtc = DateTime.MinValue;

    /// <summary>The device in an answer about the player. Right after a change Spotify may still report the volume before it.</summary>
    private void ReadVolume(JsonElement player)
    {
        _volumeCanBeSet = false;
        if (!player.TryGetProperty("device", out var device) || device.ValueKind != JsonValueKind.Object) return;

        // null on a device whose volume Spotify cannot set (a TV, a speaker group)
        if (!device.TryGetProperty("volume_percent", out var volume) || volume.ValueKind != JsonValueKind.Number) return;
        _volumeCanBeSet = !(device.TryGetProperty("supports_volume", out var supports) && supports.ValueKind == JsonValueKind.False);
        if (DateTime.UtcNow - _volumeSetUtc < VolumeIsFresh) return;

        VolumePercent = volume.GetInt32();
        _volumeSeenUtc = DateTime.UtcNow;
    }

    public async Task<ActionResult> SetVolumeAsync(int percent, CancellationToken ct = default)
    {
        if (!await EnsureAccessTokenAsync(ct)) return ActionResult.Failed(ServiceText.Of("SpotifySignIn"));

        percent = Math.Clamp(percent, 0, 100);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                // the last place of a fader must arrive, so a short pause Spotify asks for is waited out
                var limited = _rateLimitedUntilUtc - DateTime.UtcNow;
                if (limited > LongestVolumeWait) return ActionResult.Failed(ServiceText.Of("ServiceRefused"));
                if (limited > TimeSpan.Zero) await Task.Delay(limited, ct);

                using var request = new HttpRequestMessage(HttpMethod.Put, $"{ApiBaseUrl}/me/player/volume?volume_percent={percent}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AccessToken);
                using var answer = await _httpClient.SendAsync(request, ct);
                if (answer.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    _rateLimitedUntilUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(answer.Headers.RetryAfter?.Delta?.TotalSeconds ?? 5, 1, 300));
                    if (attempt == 0) continue;
                }
                if (!answer.IsSuccessStatusCode)
                {
                    return ActionResult.Failed(ServiceText.Of(answer.StatusCode switch
                    {
                        HttpStatusCode.Forbidden => "SpotifyVolume",
                        HttpStatusCode.NotFound => "SpotifyNothingPlays",
                        HttpStatusCode.Unauthorized => "SpotifySignIn",
                        _ => "ServiceRefused"
                    }));
                }

                VolumePercent = percent;
                _volumeSeenUtc = _volumeSetUtc = DateTime.UtcNow;
                return ActionResult.Ok;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            AppLog.Ignored(ex);
            return ActionResult.Failed(ServiceText.Of("ServiceRefused"));
        }
    }

    public async Task<(ActionResult Result, int Percent)> StepVolumeAsync(int change, CancellationToken ct = default)
    {
        if (!await EnsureAccessTokenAsync(ct)) return (ActionResult.Failed(ServiceText.Of("SpotifySignIn")), 0);

        if (DateTime.UtcNow - _volumeSeenUtc > VolumeIsFresh)
        {
            await RefreshPlaybackStateAsync(ct);
            if (_lastOutcome == SpotifyPollOutcome.NoPlayback) return (ActionResult.Failed(ServiceText.Of("SpotifyNothingPlays")), 0);
            if (_lastOutcome == SpotifyPollOutcome.Failed) return (ActionResult.Failed(ServiceText.Of("ServiceRefused")), 0);
            if (!_volumeCanBeSet) return (ActionResult.Failed(ServiceText.Of("SpotifyVolume")), 0);
        }

        int next = Math.Clamp(VolumePercent + change, 0, 100);
        return next == VolumePercent ? (ActionResult.Ok, next) : (await SetVolumeAsync(next, ct), next);
    }
}
