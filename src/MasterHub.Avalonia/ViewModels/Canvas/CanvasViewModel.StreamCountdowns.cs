using System;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Timers;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The keys for a raid and for ads count down while one runs: lit, with a ring and the time left. They share the clock of the timer keys, which
/// stands still when nothing counts.
/// </summary>
public partial class CanvasViewModel
{
    /// <summary>The time, replaceable for tests.</summary>
    internal Func<DateTimeOffset> StreamNow { get; set; } = () => DateTimeOffset.UtcNow;

    private bool NeedsTimerTick => _timers.NeedsTick || Keys.Any(k => k.CountdownText != null);

    /// <summary>What runs now and belongs to the key: a raid only to the key of its channel, and to the one that cancels.</summary>
    private StreamCountdown? CountdownOf(KeyItemViewModel key) => (key.AssignedAction switch
    {
        DeckActionType.TwitchStartRaid => TwitchService.ChannelKey(key.ActionParameter) == _twitchService.LastRaidTargetChannel ? _twitchService.Raid : null,
        DeckActionType.TwitchCancelRaid => _twitchService.Raid,
        DeckActionType.TwitchRunCommercial => _twitchService.Ad,
        DeckActionType.KickAdBreak => _kickService.Ad,
        _ => null
    })?.IfRunning(StreamNow());

    /// <summary>Puts the time left on the key, or takes it off. <c>true</c> = the picture has to be redrawn.</summary>
    private bool ApplyCountdown(KeyItemViewModel key)
    {
        var running = CountdownOf(key);
        int left = running?.SecondsLeft(StreamNow()) ?? 0;
        string? text = running == null ? null : TimerText.Format(TimeSpan.FromSeconds(left));
        double? ring = running == null ? null : (double)left / running.Seconds;
        bool changed = key.CountdownText != text || key.TimerRing != ring;
        if (changed) key.IsActiveToggleState = running != null;

        key.CountdownText = text;
        key.TimerRing = ring;
        return changed;
    }

    /// <summary>Before the clock starts or after something ran out: every key of the view that counts.</summary>
    private void TickCountdowns()
    {
        foreach (var key in Keys)
        {
            if (key.CountdownText != null && ApplyCountdown(key) && !_deviceService.IsStandby) RenderKeyVisual(key, sendToHardware: true);
        }
    }

    /// <summary>A second press on the key of a raid that waits takes it back.</summary>
    private void PressRaid(KeyItemViewModel key)
    {
        if (CountdownOf(key) != null) Track(key, _twitchService.CancelRaidAsync());
        else Track(key, _twitchService.StartRaidAsync(key.ActionParameter ?? ""));
    }

    private void OnRaidStarted(TwitchRaidResult raid) => ShowCountdowns();

    private void OnRaidCancelled(bool done) => ShowCountdowns();

    private void OnTwitchAdStarted(TwitchCommercialResult ad) => ShowCountdowns();

    private void ShowCountdowns() => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (_disposed) return;
        RefreshTimerKeys(render: true);
        EnsureTimerTick();
    });
}
