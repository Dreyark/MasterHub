using System.Reflection;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Actions;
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

/// <summary>T-18 LED level: a fader's LED, or the ring of a volume knob, gets brighter with the value it sets - when the user switches it on.</summary>
public sealed class LedLevelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_led_level_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    /// <summary>An audio service that only knows the main volume.</summary>
    public class VolumeAudio : DispatchProxy
    {
        public float Volume { get; set; }

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m?.Name == nameof(IAudioService.GetMasterPlaybackVolume)) return Volume;
            var t = m!.ReturnType;
            if (t == typeof(void)) return null;
            if (t == typeof(string)) return "";
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return Activator.CreateInstance(t);
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return Array.CreateInstance(t.GetGenericArguments()[0], 0);
            return t.IsValueType ? Activator.CreateInstance(t) : null;
        }
    }

    private (CanvasViewModel Canvas, BlankDeckStartupTests.RecordingDevice Device, VolumeAudio Audio, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var device = DispatchProxy.Create<IMasterHubDeviceService, BlankDeckStartupTests.RecordingDevice>();
        var audio = DispatchProxy.Create<IAudioService, VolumeAudio>();
        var canvas = new CanvasViewModel(device, F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            audio, F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        canvas.ApplyProfile(profiles.GetActiveProfile());
        var recorder = (BlankDeckStartupTests.RecordingDevice)(object)device;
        recorder.Calls.Clear();
        return (canvas, recorder, (VolumeAudio)(object)audio, profiles);
    }

    private static int Red(BlankDeckStartupTests.RecordingDevice d, string call, int index) =>
        (byte)d.Calls.Last(c => c.Name == call && Convert.ToInt32(c.Args[0]) == index).Args[1]!;

    // ── faders ──────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void AFaderLedThatFollows_GetsBrighterWithThePosition_AndIsOffAtTheBottom()
    {
        var (canvas, device, _, _) = Create();
        var slider = canvas.Sliders[1];
        slider.ColorHex = "#FF0000";
        slider.Brightness = 100;
        slider.LedFollowsValue = true;
        device.Calls.Clear();

        canvas.OnSliderValueChanged(1, 0, 0);
        int bottom = Red(device, "SetSliderLedColor", 1);
        canvas.OnSliderValueChanged(1, 128, 50);
        int middle = Red(device, "SetSliderLedColor", 1);
        canvas.OnSliderValueChanged(1, 255, 100);
        int top = Red(device, "SetSliderLedColor", 1);

        Assert.Equal(0, bottom);
        Assert.InRange(middle, 1, top - 1);
        Assert.True(top > 200, "full brightness at the top");
    }

    [AvaloniaFact]
    public void WithoutTheFlag_AFaderNeverTouchesItsLed()
    {
        var (canvas, device, _, _) = Create();
        canvas.Sliders[0].ColorHex = "#00FF00";
        device.Calls.Clear();

        canvas.OnSliderValueChanged(0, 255, 100);
        canvas.OnSliderValueChanged(0, 10, 4);

        Assert.DoesNotContain(device.Calls, c => c.Name == "SetSliderLedColor");
    }

    [AvaloniaFact]
    public void TheChosenBrightness_IsTheMostTheLedGets_AndZeroMeansFullWhenItFollows()
    {
        var (canvas, device, _, _) = Create();
        var slider = canvas.Sliders[2];
        slider.ColorHex = "#FF0000";
        slider.Brightness = 40;
        slider.LedFollowsValue = true;
        device.Calls.Clear();
        canvas.OnSliderValueChanged(2, 240, 94);
        int capped = Red(device, "SetSliderLedColor", 2);

        slider.Brightness = 0;                                             // "follows the value" with a brightness of 0 would show nothing
        device.Calls.Clear();
        canvas.OnSliderValueChanged(2, 255, 100);
        int full = Red(device, "SetSliderLedColor", 2);

        Assert.True(capped < full, "a brightness of 40 is dimmer than full");
        Assert.True(full > 200);
    }

    // ── knobs ───────────────────────────────────────────────────────────────────────────────

    private static void MakeVolumeKnob(KnobItemViewModel knob)
    {
        knob.RotateAction = RollerActionType.MasterVolume;
        knob.ColorHex = "#00FF00";
        knob.Brightness = 100;
        knob.LedFollowsValue = true;
    }

    [AvaloniaFact]
    public void AVolumeKnobRing_FollowsTheVolume()
    {
        var (canvas, device, audio, _) = Create();
        MakeVolumeKnob(canvas.Knobs[0]);

        audio.Volume = 0.5f;
        canvas.RefreshKnobLevels(push: true);
        byte half = (byte)device.Calls.Last(c => c.Name == "SetKnobLedBrightness" && Convert.ToInt32(c.Args[0]) == 0).Args[1]!;

        audio.Volume = 1.0f;
        canvas.RefreshKnobLevels(push: true);
        byte full = (byte)device.Calls.Last(c => c.Name == "SetKnobLedBrightness" && Convert.ToInt32(c.Args[0]) == 0).Args[1]!;

        audio.Volume = 0f;
        canvas.RefreshKnobLevels(push: true);
        byte silent = (byte)device.Calls.Last(c => c.Name == "SetKnobLedBrightness" && Convert.ToInt32(c.Args[0]) == 0).Args[1]!;

        Assert.Equal(50, half);
        Assert.Equal(100, full);
        Assert.Equal(0, silent);
        Assert.Equal(0, Red(device, "SetKnobLedColor", 0) + (byte)device.Calls.Last(c => c.Name == "SetKnobLedColor").Args[3]!);   // and the colour went dark with it
    }

    [AvaloniaFact]
    public void ATurn_RefreshesTheLevelAfterAShortPause_NotAtOnce()
    {
        var (canvas, device, audio, _) = Create();
        MakeVolumeKnob(canvas.Knobs[1]);
        audio.Volume = 0.25f;
        device.Calls.Clear();

        canvas.OnKnobRotated(1, 1);
        Assert.DoesNotContain(device.Calls, c => c.Name == "SetKnobLedBrightness");               // Windows has not changed the volume yet

        Assert.True(canvas.IsKnobLevelRefreshPending);                                              // armed, one read for a run of turns
        canvas.OnKnobLevelTick(null, EventArgs.Empty);                                              // the pause is over
        Assert.False(canvas.IsKnobLevelRefreshPending);

        Assert.Equal((byte)25, device.Calls.Last(c => c.Name == "SetKnobLedBrightness").Args[1]);
    }

    [AvaloniaFact]
    public void OnlyAVolumeKnob_Follows_AndEditingTheColourKeepsTheLevel()
    {
        var (canvas, device, audio, _) = Create();
        MakeVolumeKnob(canvas.Knobs[0]);
        canvas.Knobs[1].RotateAction = RollerActionType.ScrollVertical;                              // follows no volume
        canvas.Knobs[1].LedFollowsValue = true;
        canvas.Knobs[1].ColorHex = "#0000FF";
        canvas.Knobs[1].Brightness = 100;
        audio.Volume = 0.4f;

        canvas.RefreshKnobLevels(push: true);
        Assert.Equal(100, canvas.Knobs[1].LedLevel);                                                 // a scroll knob stays at full
        Assert.Equal(40, canvas.Knobs[0].LedLevel);

        device.Calls.Clear();
        canvas.Knobs[0].ColorHex = "#FF00FF";                                                        // the user picks another colour
        Assert.Equal((byte)40, device.Calls.Last(c => c.Name == "SetKnobLedBrightness" && Convert.ToInt32(c.Args[0]) == 0).Args[1]);
    }

    // ── saving, and the call reaction in the inspector ──────────────────────────────────────

    [AvaloniaFact]
    public void TheFlags_AreSavedWithTheProfile_AndAnOldProfileHasThemOff()
    {
        var (canvas, _, _, profiles) = Create();
        canvas.Sliders[3].LedFollowsValue = true;
        MakeVolumeKnob(canvas.Knobs[2]);

        canvas.SaveCurrentStateToActiveProfile();
        var saved = profiles.GetActiveProfile();
        Assert.True(saved.Sliders[3].LedFollowsValue);
        Assert.False(saved.Sliders[0].LedFollowsValue);
        Assert.True(saved.Knobs[2].LedFollowsValue);
        Assert.False(saved.Knobs[0].LedFollowsValue);

        var (other, _, _, _) = Create();
        other.ApplyProfile(saved);
        Assert.True(other.Sliders[3].LedFollowsValue);
        Assert.True(other.Knobs[2].LedFollowsValue);

        const string old = """{"Index":1,"TargetType":0,"TargetProcessName":"","DisplayTarget":"","ColorHex":"#38BDF8","Brightness":100}""";
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<SliderAssignmentModel>(old)!.LedFollowsValue);
    }

    [AvaloniaFact]
    public void TheCallReaction_IsOnByDefault_AndTheInspectorSavesIt()
    {
        var (canvas, _, _, profiles) = Create();
        Assert.True(canvas.BaseStation.StatusCalls);

        canvas.BaseStation.StatusCalls = false;

        Assert.False(profiles.GetAppSettings().StatusLights.Calls);
        canvas.BaseStation.StatusCalls = true;
        Assert.True(profiles.GetAppSettings().StatusLights.Calls);
    }
}
