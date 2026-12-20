using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Faders that move a source in the mixer of OBS or Streamlabs Desktop (T-34 #14 / #21).</summary>
public partial class CanvasViewModel
{
    private readonly record struct MixerMove(int Fader, AudioTargetType Target, string Source, int Percent);

    /// <summary>One per fader: two faders moved together do not hold each other up.</summary>
    private readonly Dictionary<int, LatestValueSender<MixerMove>> _mixerFaders = new();

    private void MoveMixerFader(SliderItemViewModel slider, int percent)
    {
        string source = slider.TargetProcessName.Trim();
        if (source.Length == 0) return;

        if (!_mixerFaders.TryGetValue(slider.Index, out var sender))
        {
            sender = new LatestValueSender<MixerMove>(SendMixerMoveAsync, TimeSpan.FromMilliseconds(30), TimeSpan.FromSeconds(3));
            _mixerFaders[slider.Index] = sender;
        }
        sender.Post(new MixerMove(slider.Index, slider.TargetType, source, percent));
    }

    private async Task<bool> SendMixerMoveAsync(MixerMove move)
    {
        if (_disposed) return true;

        bool obs = move.Target == AudioTargetType.ObsSource;
        bool sent = obs
            ? await EnsureObsConnectedAsync() && await _obsService.SetSourceVolumeAsync(move.Source, move.Percent)
            : await EnsureStreamlabsConnectedAsync() && await _streamlabsService.SetVolumeAsync(move.Source, move.Percent);

        if (!sent && !_disposed)
        {
            Notices.Post(NoticeLevel.Warning, string.Format(
                LocalizationService.Instance.GetString("Notice_MixerFader", "Fader {0}: {1} is not connected or has no audio source \"{2}\"."),
                move.Fader + 1, obs ? "OBS" : "Streamlabs", move.Source), "mixerfader:" + move.Fader);
        }
        return sent;
    }
}
