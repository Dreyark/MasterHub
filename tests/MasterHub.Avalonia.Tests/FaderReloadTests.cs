using System.Reflection;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Audio;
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
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>A fader keeps what it controls when its profile is loaded again, whatever its name on screen says.</summary>
public sealed class FaderReloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_fader_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    [AvaloniaTheory]
    [InlineData(AudioTargetType.ForegroundApp, "", "Program on top")]
    [InlineData(AudioTargetType.EverythingElse, "", "Everything else")]
    [InlineData(AudioTargetType.HomeAssistantLight, "light.desk", "Home Assistant: light brightness")]
    [InlineData(AudioTargetType.Process, "Spotify", "Spotify")]
    [InlineData(AudioTargetType.MasterPlayback, "", "Main volume")]
    public void SavedTarget_SurvivesLoadingTheProfile(AudioTargetType type, string process, string display)
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var profile = profiles.GetActiveProfile();
        var saved = profile.Sliders.Single(s => s.Index == 1);
        saved.TargetType = type;
        saved.TargetProcessName = process;
        saved.DisplayTarget = display;
        profiles.SaveProfile(profile);

        var canvas = new CanvasViewModel(DispatchProxy.Create<IMasterHubDeviceService, BlankDeckStartupTests.RecordingDevice>(),
            F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            DispatchProxy.Create<IAudioService, LedLevelTests.VolumeAudio>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        canvas.ApplyProfile(profiles.GetActiveProfile());

        Assert.Equal(type, canvas.Sliders[1].TargetType);
        Assert.Equal(process, canvas.Sliders[1].TargetProcessName);
    }
}
