using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Keys that switch the audio device: what a press does, and which of the two devices Windows uses now.</summary>
public partial class CanvasViewModel
{
    private IReadOnlyList<AudioDeviceInfo>? _audioDevicesSeen;
    private bool _audioDevicesReading;
    private bool _audioDevicesAgain;

    /// <summary>
    /// One press of an "audio device switch" key: toggles the Windows default device between the key's two devices.
    /// The decision is <see cref="AudioSwitchPlanner"/> (pure); a missing device or a refusal marks the key as failed.
    /// The COM calls run off the UI thread. The volume knob and mute keys resolve the default device on every call, so they
    /// follow the switch without any re-binding (B-19).
    /// </summary>
    private void SwitchAudioDevice(KeyItemViewModel key)
    {
        if (_audioDevices is { } service) Track(key, SwitchAudioDeviceAsync(service, AudioSwitchParameter.Parse(key.ActionParameter)));
    }

    private async Task<ActionResult> SwitchAudioDeviceAsync(IAudioDeviceService service, AudioSwitchParameter parameter)
    {
        var result = await Task.Run(() =>
        {
            var plan = AudioSwitchPlanner.Plan(service.GetAllDevices(), parameter);
            if (plan.Target is not { } target) return ActionResult.Failed(KeyItemViewModel.AudioSwitchProblemOf(plan.Problem));
            return service.SetDefault(target.Id, out string error) ? ActionResult.Ok : ActionResult.Failed($"{AudioDeviceNames.Normalize(target.Name)}: {error}");
        });
        await RefreshAudioSwitchKeysAsync();
        return result;
    }

    /// <summary>Windows tells this on a thread of its own, several times for one change, and also for a device that came or went.</summary>
    private void OnAudioDevicesChanged() => Dispatcher.UIThread.Post(() => _ = RefreshAudioSwitchKeysAsync());

    /// <summary>Asks Windows for its devices while such a key is on the deck. A call while one is running makes that one go round once more.</summary>
    private async Task RefreshAudioSwitchKeysAsync()
    {
        if (_audioDevices is not { } service || !Keys.Any(k => k.AssignedAction == DeckActionType.AudioOutputSwitch)) return;
        if (_audioDevicesReading)
        {
            _audioDevicesAgain = true;
            return;
        }

        _audioDevicesReading = true;
        try
        {
            do
            {
                _audioDevicesAgain = false;
                var devices = await Task.Run(service.GetAllDevices);
                if (_disposed) return;
                _audioDevicesSeen = devices;
                ShowReportedState(DeckActionType.AudioOutputSwitch);
            }
            while (_audioDevicesAgain);
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Ignored(ex); }   // the app is closing
        finally { _audioDevicesReading = false; }
    }
}
