using System.Text.Json;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.ViewModels.Pages;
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

/// <summary>The keys show what Streamlabs reports; the Settings card stores the connection.</summary>
public sealed class StreamlabsUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_slobsui_" + Guid.NewGuid().ToString("N"));
    private string _streaming = "live";
    private readonly List<double> _volumes = new();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private Task<JsonElement?> Answer(string resource, string method, object?[] args, CancellationToken ct)
    {
        object? reply = (resource, method) switch
        {
            ("StreamingService", "getModel") => new { streamingStatus = _streaming, recordingStatus = "offline", replayBufferStatus = "offline" },
            ("TransitionsService", "getModel") => new { studioMode = false },
            ("Audio[mic]", "getModel") => new { name = "Mic/Aux", fader = new { deflection = Level() } },
            ("AudioService", "getSources") => new[] { new { resourceId = "Audio[mic]", name = "Mic/Aux" } },
            _ => null
        };
        if (method == "setDeflection") lock (_volumes) _volumes.Add((double)args[0]!);
        return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply));
    }

    private double Level() { lock (_volumes) return _volumes.Count > 0 ? _volumes[^1] : 0.5; }

    private static CanvasViewModel Create(StreamlabsService streamlabs, ProfileService profiles)
    {
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), new KeyMotionUiTests.FakeAnimator(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), streamlabs, profiles)
        {
            Notices = new NoticeCenter()
        };
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return canvas;
    }

    [AvaloniaFact]
    public async Task AFader_MovesASourceOfTheMixer_AndItsNameIsTypedInTheInspector()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var streamlabs = new StreamlabsService(Answer);
        var canvas = Create(streamlabs, profiles);
        canvas.SuppressAudioOnStartup = false;
        var fader = canvas.Sliders[0];
        fader.SetTarget(AudioTargetType.StreamlabsSource, "", "Streamlabs");
        Assert.True(fader.NeedsTargetName);
        canvas.OnSliderValueChanged(0, 10, 4);   // no name yet: nothing to do, nothing to warn about

        fader.TargetName = "Mic/Aux";
        Assert.Equal("Streamlabs: Mic/Aux", fader.SelectedTarget);
        for (int percent = 5; percent <= 80; percent++) canvas.OnSliderValueChanged(0, 0, percent);
        for (int i = 0; i < 300 && !Sent(0.8); i++) await Task.Delay(10);

        Assert.True(Sent(0.8));
        Assert.True(_volumes.Count < 40, $"{_volumes.Count} sends for 76 steps");
        Assert.Empty(canvas.Notices.Current);
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.SliderInspectorView { DataContext = fader }, "inspector_mixerfader", 340, 460);

        fader.TargetName = "Nobody";
        canvas.OnSliderValueChanged(0, 0, 20);
        for (int i = 0; i < 300 && canvas.Notices.Current.Count == 0; i++) await Task.Delay(10);
        Assert.Contains("Nobody", Assert.Single(canvas.Notices.Current).Text);

        bool Sent(double volume) { lock (_volumes) return _volumes.Contains(volume); }
    }

    [AvaloniaFact]
    public async Task AKnob_StepsASourceOfTheMixer_AndNoStepIsLost()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var streamlabs = new StreamlabsService(Answer);
        var canvas = Create(streamlabs, profiles);
        var knob = canvas.Knobs[0];
        knob.RotateAction = RollerActionType.StreamlabsSourceVolume;
        Assert.True(knob.IsSourceAction);
        canvas.OnKnobRotated(0, 1);   // no name yet: nothing to do
        knob.RotateModes = "Mic/Aux";
        canvas.Rollers[1].AssignedAction = RollerActionType.StreamlabsSourceVolume;
        canvas.Rollers[1].Parameter = "Mic/Aux";

        for (int i = 0; i < 15; i++) canvas.OnKnobRotated(0, 1);   // 50 % and 15 steps of 2 %
        for (int i = 0; i < 300 && Math.Abs(Level() - 0.8) > 0.001; i++) await Task.Delay(10);
        Assert.Equal(0.8, Level(), 3);
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.KnobInspectorView { DataContext = knob }, "inspector_mixerknob", 340, 760);

        canvas.AddNewPage();   // saves the profile
        var again = Create(streamlabs, new ProfileService(_dir, new SecretProtectionService()));
        Assert.Equal("Mic/Aux", again.Knobs[0].RotateModes);
        Assert.Equal("Mic/Aux", again.Rollers[1].Parameter);

        knob.RotateAction = RollerActionType.Modes;
        Assert.Equal("", knob.RotateModes);   // the name of a source is no list of modes
        canvas.Rollers[1].Parameter = "Nobody";
        for (int i = 0; i < 20; i++) canvas.OnRollerRotated(1, 1);
        for (int i = 0; i < 300 && canvas.Notices.Current.Count == 0; i++) await Task.Delay(10);
        Assert.Contains("Nobody", Assert.Single(canvas.Notices.Current).Text);
    }

    [AvaloniaFact]
    public void AFaderForALight_TakesTheEntityFromTheInspector_AndKeepsIt()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var streamlabs = new StreamlabsService(Answer);
        var canvas = Create(streamlabs, profiles);
        canvas.Sliders[2].SetTarget(AudioTargetType.HomeAssistantLight, "", "Home Assistant");
        canvas.Sliders[2].TargetName = "light.desk";
        canvas.AddNewPage();   // saves the profile

        var again = Create(streamlabs, new ProfileService(_dir, new SecretProtectionService())).Sliders[2];
        Assert.Equal((AudioTargetType.HomeAssistantLight, "light.desk"), (again.TargetType, again.TargetProcessName));
        Assert.Contains("light.desk", again.SelectedTarget);

        again.SetTarget(AudioTargetType.Process, "Spotify", "Spotify");
        Assert.False(again.NeedsTargetName);
    }

    [AvaloniaFact]
    public async Task AKey_ShowsWhetherTheStreamRuns()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var streamlabs = new StreamlabsService(Answer);
        var canvas = Create(streamlabs, profiles);
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.StreamlabsStreamToggle;

        Assert.True(await streamlabs.EnsureConnectedAsync("127.0.0.1", 59650, null));
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(key.IsActiveToggleState);

        _streaming = "offline";
        await streamlabs.RefreshStateAsync();
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(key.IsActiveToggleState);
    }

    [AvaloniaFact]
    public void TheCard_SavesWhatIsTyped_AndRefusesABadPort()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        using var streamlabs = new StreamlabsService(Answer);
        using var card = new StreamlabsCardViewModel(streamlabs, profiles);

        card.Port = "abc";
        card.SaveCommand.Execute(null);
        Assert.Equal(59650, profiles.GetStreamlabsSettings().Port);
        Assert.NotEqual("", card.Status);

        card.Host = " 192.168.1.5 ";
        card.Port = "59651";
        card.Token = "abc123";
        card.SaveCommand.Execute(null);
        var saved = profiles.GetStreamlabsSettings();
        Assert.Equal(("192.168.1.5", 59651, "abc123"), (saved.Host, saved.Port, saved.ApiToken));

        Shot.Render(new MasterHub.Avalonia.Views.Pages.StreamlabsSettingsCardView { DataContext = card }, "settings_streamlabs", 620, 300);
    }
}
