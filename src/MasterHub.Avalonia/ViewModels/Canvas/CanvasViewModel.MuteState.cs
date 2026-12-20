using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using MasterHub.Core.Actions;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The "mute" keys of the speakers and the microphone show what Windows says, also when it was muted elsewhere (a headset button,
/// a meeting app, the mixer). Asked once a second, and only while such a key is on the view.
/// </summary>
public partial class CanvasViewModel
{
    private static readonly TimeSpan MutePoll = TimeSpan.FromSeconds(1);

    private DispatcherTimer? _muteTimer;
    private int _muteLooks;       // a newer look makes an older answer stale
    private bool _muteReading;
    private bool _speakerMuteShown;
    private bool _micMuteShown;

    /// <summary>A view was shown or changed: its mute keys are set at once, and watched while they are there.</summary>
    private void SyncMuteKeys()
    {
        _speakerMuteShown = Keys.Any(k => k.AssignedAction == DeckActionType.MasterMute);
        _micMuteShown = Keys.Any(k => k.AssignedAction == DeckActionType.MicMute);

        if (!_speakerMuteShown && !_micMuteShown)
        {
            StopMuteTimer();
            return;
        }

        _muteTimer ??= new DispatcherTimer(MutePoll, DispatcherPriority.Background, MuteTick);
        ShowMuteState();
    }

    private async void MuteTick(object? sender, EventArgs e)
    {
        if (_disposed || _muteReading || _deviceService.IsStandby) return;
        _muteReading = true;
        try
        {
            int look = _muteLooks;
            var (speaker, mic) = await Task.Run(ReadMuteState); // Windows audio can be slow to answer
            if (look == _muteLooks) ApplyMuteState(speaker, mic);
        }
        catch (Exception swallowed) { AppLog.Ignored(swallowed); }
        finally { _muteReading = false; }
    }

    private (bool? Speaker, bool? Microphone) ReadMuteState() => (
        _speakerMuteShown ? _audioService.IsMasterPlaybackMuted() : null,
        _micMuteShown ? _audioService.IsMasterRecordingMuted() : null);

    private void ShowMuteState()
    {
        _muteLooks++;
        var (speaker, mic) = ReadMuteState();
        ApplyMuteState(speaker, mic);
    }

    private void ApplyMuteState(bool? speaker, bool? microphone)
    {
        if (_disposed) return;
        foreach (var key in Keys)
        {
            bool? muted = key.AssignedAction switch
            {
                DeckActionType.MasterMute => speaker,
                DeckActionType.MicMute => microphone,
                _ => null
            };
            if (muted == null || key.IsActiveToggleState == muted) continue;

            key.IsActiveToggleState = muted.Value;
            if (!_isApplyingProfile) RenderKeyVisual(key, sendToHardware: true);
        }
    }

    private void StopMuteTimer()
    {
        _muteTimer?.Stop();
        _muteTimer = null;
    }
}
