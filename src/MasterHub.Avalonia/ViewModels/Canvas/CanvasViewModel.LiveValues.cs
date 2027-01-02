using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Actions;
using MasterHub.Core.LiveValues;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Live-value keys (T-11): tells the service which sources are on screen and shows what it reads.</summary>
public partial class CanvasViewModel
{
    private readonly ILiveValueService? _liveValues;

    /// <summary>Only the live values of the view that is on the deck, and the one on the dial, are fetched (the page the user left stops being polled).</summary>
    private void UpdateLiveValueDemand()
    {
        if (_liveValues == null) return;
        var shown = Keys.Select(LiveSourceOf).OfType<LiveValueSettings>().ToList();
        if (DialShowsLiveValue) shown.Add(Dial.ShownLiveSettings);
        _liveValues.SetDemand(shown);
    }

    /// <summary>What a key fetches: its live value, or the viewers of its YouTube channel. <c>null</c> for every other key.</summary>
    private static LiveValueSettings? LiveSourceOf(KeyItemViewModel key) => key.AssignedAction switch
    {
        DeckActionType.LiveValue => key.LiveSettings,
        DeckActionType.YouTubeLiveViewers => new LiveValueSettings { Kind = LiveValueSourceKind.YouTubeViewers, Channel = key.ActionParameter ?? "" },
        _ => null
    };

    private void ApplyViewers(KeyItemViewModel key)
    {
        if (_liveValues == null) return;
        var reading = _liveValues.GetReading(LiveSourceOf(key)!);
        key.LiveValueText = reading.State switch
        {
            LiveReadingState.Ok => reading.Numeric is { } viewers ? FormatViewerCount((int)viewers) : "OFFLINE",
            LiveReadingState.Loading => null,   // the key says which channel it is for
            _ => "–"
        };
    }

    private static string FormatViewerCount(int count)
    {
        if (count >= 1_000_000) return $"{count / 1_000_000.0:0.#}M";
        if (count >= 1_000) return $"{count / 1_000.0:0.#}K";
        return count.ToString();
    }

    /// <summary>A press on the viewers key asks at once; false when YouTube gave no answer.</summary>
    private async Task<bool> RefreshViewersAsync(KeyItemViewModel key)
    {
        if (_liveValues == null) return false;
        var source = LiveSourceOf(key)!;
        await _liveValues.RefreshNowAsync(source);
        return _liveValues.GetReading(source).State == LiveReadingState.Ok;
    }

    /// <summary>Puts the current reading of a live-value key on the key (text, severity colour).</summary>
    internal void ApplyLiveReading(KeyItemViewModel key)
    {
        if (_liveValues == null || key.AssignedAction != DeckActionType.LiveValue) return;

        var display = LiveValueFormatter.Render(_liveValues.GetReading(key.LiveSettings), key.LiveSettings);
        key.LiveValueText = display.Text;
        key.LiveSeverity = display.Severity;
        key.LiveBlink = display.Blink;
        key.LiveBlinkOn = display.Blink && _liveBlinkOn;
        if (display.Blink) EnsureLiveBlink();
    }

    // ── blinking of a calendar key in the last 5 minutes before the event ─────────────────────
    // One shared tick, only while some key on the deck blinks; the picture is redrawn about once a second
    // (well under the 3 flashes/s limit) and nothing is drawn while the deck sleeps.

    private global::Avalonia.Threading.DispatcherTimer? _liveBlinkTimer;
    private bool _liveBlinkOn;

    internal bool IsLiveBlinkRunning => _liveBlinkTimer?.IsEnabled == true;

    private void EnsureLiveBlink()
    {
        if (_disposed) return;
        _liveBlinkTimer ??= CreateLiveBlinkTimer();
        if (!_liveBlinkTimer.IsEnabled) _liveBlinkTimer.Start();
    }

    private global::Avalonia.Threading.DispatcherTimer CreateLiveBlinkTimer()
    {
        var timer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => OnLiveBlinkTick();
        return timer;
    }

    /// <summary>One step of the blink: flips the phase and redraws the keys that blink. Stops by itself when none does.</summary>
    internal void OnLiveBlinkTick()
    {
        if (_disposed) return;

        var blinking = Keys.Where(k => k.AssignedAction == DeckActionType.LiveValue && k.LiveBlink).ToList();
        if (blinking.Count == 0 && !DialBlinks)
        {
            _liveBlinkTimer?.Stop();
            _liveBlinkOn = false;
            return;
        }

        _liveBlinkOn = !_liveBlinkOn;
        foreach (var key in blinking)
        {
            key.LiveBlinkOn = _liveBlinkOn;
            if (!_deviceService.IsStandby) RenderKeyVisual(key, sendToHardware: true);
        }
        if (DialBlinks) RefreshDialFace();
    }

    private void DisposeLiveBlink()
    {
        _liveBlinkTimer?.Stop();
        _liveBlinkTimer = null;
    }

    private void OnLiveReadingChanged(string sourceId)
    {
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            foreach (var key in Keys.Where(k => LiveSourceOf(k)?.SourceId() == sourceId))
            {
                UpdateKeyMonitoringValue(key);
                RenderKeyVisual(key, sendToHardware: true);
            }
            if (DialShowsLiveValue && Dial.ShownLiveSettings.SourceId() == sourceId) RefreshDialFace();
        });
    }

    /// <summary>A press fetches the value at once; a command that is not approved yet asks first (the exact line is shown).</summary>
    internal bool TryExecuteLiveValueAction(KeyItemViewModel key)
    {
        if (key.AssignedAction != DeckActionType.LiveValue) return false;
        _ = PressLiveValueAsync(key);
        return true;
    }

    private async Task PressLiveValueAsync(KeyItemViewModel key)
    {
        var service = _liveValues;
        if (service == null) return;

        var settings = key.LiveSettings;
        OpenPressTarget(settings.PressOpens);
        if (settings.Kind == LiveValueSourceKind.Command && settings.IsConfigured && !service.IsCommandApproved(settings.Command))
        {
            bool allowed = await _confirmDialog.ConfirmAsync(ConfirmRequests.AllowCommand(settings.Command), TimeSpan.FromSeconds(30));
            if (!allowed) return;
            service.ApproveCommand(settings.Command);
        }

        if (settings.Kind == LiveValueSourceKind.Obs) await EnsureObsConnectedAsync();   // like every other key for OBS
        await service.RefreshNowAsync(settings);
    }

    /// <summary>"Press opens": a web address goes to the browser, anything else (file, folder, program) is opened like the Open application action.</summary>
    private void OpenPressTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;

        try
        {
            if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                _systemControl.OpenWebsite(target);
            else
                _systemControl.OpenApplication(target);
        }
        catch (Exception ex)
        {
            MasterHub.Core.Diagnostics.AppLog.Write($"[LiveValue] press opens failed: {ex.Message}");
        }
    }
}
