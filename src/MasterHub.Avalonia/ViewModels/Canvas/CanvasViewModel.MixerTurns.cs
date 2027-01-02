using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// Knobs, rollers and the dial that move a source in the mixer of OBS or Streamlabs Desktop, or a volume of Discord or Spotify. A turn only says "a bit more",
/// so the level is read from the program first; steps that arrive meanwhile are added up.
/// </summary>
public partial class CanvasViewModel
{
    private const int MixerStepPercent = 2;
    private static readonly TimeSpan MixerRest = TimeSpan.FromSeconds(3);

    private sealed class MixerTurn
    {
        public int Steps;
        public long QuietUntil;   // after a failure the turns are dropped for a while, not saved up for one big jump
        public LatestValueSender<bool> Sender = null!;
    }

    /// <summary>One per source, so two controls of the same source do not overwrite each other's steps.</summary>
    private readonly Dictionary<(RollerActionType Job, string Source), MixerTurn> _mixerTurns = new();

    private void TurnMixerSource(RollerActionType job, string? source, int steps)
    {
        source = job.NeedsSource() ? (source ?? "").Trim() : job.TakesName() ? HomeAssistantLevels.EntityOf(source) : "";
        if ((source.Length == 0 && job.NeedsSource()) || steps == 0) return;

        if (!_mixerTurns.TryGetValue((job, source), out var turn))
        {
            turn = new MixerTurn();
            var added = turn;
            turn.Sender = new LatestValueSender<bool>(_ => SendMixerTurnAsync(job, source, added), TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(30));
            _mixerTurns[(job, source)] = turn;
        }
        if (Environment.TickCount64 < Volatile.Read(ref turn.QuietUntil)) return;

        Interlocked.Add(ref turn.Steps, steps);
        turn.Sender.Post(true);
    }

    private async Task<bool> SendMixerTurnAsync(RollerActionType job, string source, MixerTurn turn)
    {
        int steps = Interlocked.Exchange(ref turn.Steps, 0);
        if (_disposed || steps == 0) return true;

        if (job == RollerActionType.HomeAssistantLightBrightness)
        {
            if (await TurnHomeLevelAsync(source, steps)) return true;
            RestAfterFailure(turn);
            return false;
        }

        int? level = null;
        try { level = await StepMixerSourceAsync(job, source, steps * MixerStepPercent); }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Ignored(ex); }
        if (_disposed) return true;

        if (level is { } percent)
        {
            if (ShowsValuesOnDial) global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_disposed) _overlay!.ShowValue(source.Length > 0 ? source : RollerNames.Of(job), Math.Min(percent, 100)); });
            return true;
        }

        RestAfterFailure(turn);
        if (!job.NeedsSource()) return false;   // it has already said why
        Notices.Post(NoticeLevel.Warning, string.Format(
            LocalizationService.Instance.GetString("Notice_MixerSource", "{0} is not connected or has no audio source \"{1}\"."),
            job == RollerActionType.ObsSourceVolume ? "OBS" : "Streamlabs", source), $"mixerturn:{job}:{source}");
        return false;
    }

    private static void RestAfterFailure(MixerTurn turn)
    {
        Volatile.Write(ref turn.QuietUntil, Environment.TickCount64 + (long)MixerRest.TotalMilliseconds);
        Interlocked.Exchange(ref turn.Steps, 0);
    }

    /// <summary>The new level, or <c>null</c> when the program or the source cannot be reached.</summary>
    private async Task<int?> StepMixerSourceAsync(RollerActionType job, string source, int change)
    {
        if (job == RollerActionType.SpotifyVolume)
        {
            var (result, percent) = await _spotifyService.StepVolumeAsync(change);
            return await TellSpotifyVolumeAsync(result) ? percent : null;
        }
        if (!job.NeedsSource())
        {
            int? volume = await StepDiscordVolumeAsync(job == RollerActionType.DiscordMicVolume, change);
            if (volume == null) PostDiscordVolumeNotice();
            return volume;
        }

        bool obs = job == RollerActionType.ObsSourceVolume;
        if (!(obs ? await EnsureObsConnectedAsync() : await EnsureStreamlabsConnectedAsync())) return null;

        int? now = obs ? await _obsService.GetSourceVolumeAsync(source) : await _streamlabsService.GetVolumeAsync(source);
        if (now is not { } level) return null;
        if (level >= 100 && change > 0) return level;   // OBS can hold a source above 0 dB: turning up must not pull it down

        int next = Math.Clamp(level + change, 0, 100);
        if (next == level) return level;
        bool sent = obs ? await _obsService.SetSourceVolumeAsync(source, next) : await _streamlabsService.SetVolumeAsync(source, next);
        return sent ? next : null;
    }

    private async Task<int?> StepDiscordVolumeAsync(bool microphone, int change)
    {
        if (!DiscordReports || await _discordService.GetVoiceSettingsAsync() is not { } now) return null;

        int level = (int)Math.Round(microphone ? now.InputVolume : now.OutputVolume);
        if (level >= 100 && change > 0) return level;   // what you hear can be set above 100 % in Discord itself; a turn does not go there

        int next = change > 0 ? Math.Min(level + change, 100) : Math.Max(level + change, 0);
        return next == level || await _discordService.SetVoiceVolumeAsync(microphone, next) ? next : null;
    }
}
