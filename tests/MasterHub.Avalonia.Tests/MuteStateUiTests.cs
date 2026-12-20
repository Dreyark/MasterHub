using System.Reflection;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Devices;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Notices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>The mute keys follow Windows, not the number of presses.</summary>
public sealed class MuteStateUiTests : IDisposable
{
    public class FakeMute : DispatchProxy
    {
        public bool Speaker;
        public bool Microphone;

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(IAudioService.IsMasterPlaybackMuted) => Speaker,
            nameof(IAudioService.IsMasterRecordingMuted) => Microphone,
            nameof(IAudioService.ToggleMasterPlaybackMute) => Speaker = !Speaker,
            nameof(IAudioService.ToggleMasterRecordingMute) => Microphone = !Microphone,
            _ => method.ReturnType == typeof(void) ? null : method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null
        };
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_mute_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    [AvaloniaFact]
    public void TheKeys_ShowTheSystemState_FromTheStart_AndAfterAPress()
    {
        var audio = DispatchProxy.Create<IAudioService, FakeMute>();
        var system = (FakeMute)(object)audio;
        system.Microphone = true;   // muted before the app looked
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), new KeyMotionUiTests.FakeAnimator(), F<ISystemControlService>(),
            audio, F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles)
        {
            Notices = new NoticeCenter()
        };
        var profile = profiles.GetActiveProfile();
        profile.Pages[0].Keys[0].Action = DeckActionType.MicMute;
        profile.Pages[0].Keys[1].Action = DeckActionType.MasterMute;
        canvas.ApplyProfile(profile, saveCurrent: false);
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.True(canvas.Keys[0].IsActiveToggleState);
        Assert.False(canvas.Keys[1].IsActiveToggleState);

        canvas.ExecuteKeyAction(canvas.Keys[0]);
        Assert.False(system.Microphone);
        Assert.False(canvas.Keys[0].IsActiveToggleState);

        system.Speaker = true;                       // muted elsewhere
        canvas.ExecuteKeyAction(canvas.Keys[0]);     // any look at the system brings it in; the timer does the same each second
        Assert.True(canvas.Keys[1].IsActiveToggleState);
        Assert.True(canvas.Keys[0].IsActiveToggleState);
    }
}
