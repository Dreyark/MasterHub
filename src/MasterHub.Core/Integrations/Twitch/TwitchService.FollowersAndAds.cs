using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Followers-only chat, and pushing the next ad back.</summary>
public sealed partial class TwitchService
{
    /// <summary>Three months, the longest that Twitch takes.</summary>
    private const int MostFollowMinutes = 129600;

    private bool _isFollowersOnly;

    public event Action<bool>? FollowersOnlyStateChanged;

    public bool IsFollowersOnly
    {
        get => _isFollowersOnly;
        private set
        {
            if (_isFollowersOnly == value) return;
            _isFollowersOnly = value;
            FollowersOnlyStateChanged?.Invoke(value);
        }
    }

    public async Task<bool> ToggleFollowersOnlyAsync(int minutes = 0, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || string.IsNullOrEmpty(ChannelName)) return false;

        bool wanted = !IsFollowersOnly;
        var body = new Dictionary<string, object> { ["follower_mode"] = wanted };
        if (wanted) body["follower_mode_duration"] = Math.Clamp(minutes, 0, MostFollowMinutes);
        if (!await PatchChatSettingsAsync(body, cancellationToken)) return false;

        IsFollowersOnly = wanted;
        return true;
    }

    public async Task<ActionResult> SnoozeNextAdAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnsureHelixCredentialsAsync(cancellationToken)) return ActionResult.Failed(ServiceText.Of("TwitchNotSignedIn"));

        var (status, answer, _) = await HelixCallAsync(HttpMethod.Post,
            $"channels/ads/schedule/snooze?broadcaster_id={Uri.EscapeDataString(_cachedBroadcasterId!)}", null, cancellationToken);
        using (answer)
        {
            return status switch
            {
                null => ActionResult.Failed(ServiceText.Of("ServiceRefused")),
                HttpStatusCode.BadRequest => ActionResult.Failed(ServiceText.Of("TwitchNoAdAhead")),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ActionResult.Failed(ServiceText.Of("TwitchSignInAgain")),
                HttpStatusCode.TooManyRequests => ActionResult.Failed(ServiceText.Of("TwitchNoSnoozeLeft")),
                _ when answer == null => ActionResult.Failed(ServiceText.Of("TwitchHttp", (int)status)),
                _ => ActionResult.Ok
            };
        }
    }
}
