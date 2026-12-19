using System.Reflection;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.Views.Inspector;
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

/// <summary>T-05 on the push buttons that are not keys: a knob's click and the dial's click can Hold and Double next to the tap.</summary>
public sealed class ControlGestureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_ctl_gesture_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private (CanvasViewModel Canvas, LiveValueBlinkTests.RecordingSystem System, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var system = DispatchProxy.Create<ISystemControlService, LiveValueBlinkTests.RecordingSystem>();
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), system,
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return (canvas, (LiveValueBlinkTests.RecordingSystem)(object)system, profiles);
    }

    private static void GiveThreeBindings(KnobItemViewModel knob)
    {
        knob.PressAction = DeckActionType.OpenWebsite;
        knob.PressActionParameter = "https://tap.test";
        knob.Gestures.HoldAction = DeckActionType.OpenApplication;
        knob.Gestures.HoldParameter = "hold.exe";
        knob.Gestures.DoubleAction = DeckActionType.OpenWebsite;
        knob.Gestures.DoubleParameter = "https://double.test";
    }

    /// <summary>Lets the engine's timer thread and the UI thread run until <paramref name="done"/> holds (or a few seconds pass).</summary>
    private static void WaitUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }
        Dispatcher.UIThread.RunJobs();
    }

    // ── what each gesture runs ──────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ARecognisedGesture_RunsItsOwnBinding()
    {
        var (canvas, system, _) = Create();
        GiveThreeBindings(canvas.Knobs[1]);

        canvas.RunControlGesture(CanvasViewModel.KnobGestureBase + 1, KeyGesture.Press);
        canvas.RunControlGesture(CanvasViewModel.KnobGestureBase + 1, KeyGesture.Hold);
        canvas.RunControlGesture(CanvasViewModel.KnobGestureBase + 1, KeyGesture.Double);

        Assert.Equal(new[] { "OpenWebsite:https://tap.test", "OpenApplication:hold.exe", "OpenWebsite:https://double.test" }, system.Opened);
    }

    [AvaloniaFact]
    public void TheDial_HasItsOwnGestures_AndAnUnboundGestureDoesNothing()
    {
        var (canvas, system, _) = Create();
        canvas.Dial!.Gestures.HoldAction = DeckActionType.OpenWebsite;
        canvas.Dial.Gestures.HoldParameter = "https://dial-hold.test";

        canvas.RunControlGesture(CanvasViewModel.DialGestureId, KeyGesture.Hold);
        canvas.RunControlGesture(CanvasViewModel.DialGestureId, KeyGesture.Double);   // no Double binding
        canvas.RunControlGesture(CanvasViewModel.DialGestureId, KeyGesture.Press);    // no tap action either

        Assert.Equal(new[] { "OpenWebsite:https://dial-hold.test" }, system.Opened);
    }

    // ── through the real engine ─────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void AKnobWithoutGestures_StillFiresItsTapOnTheWayDown()
    {
        var (canvas, system, _) = Create();
        canvas.Knobs[0].PressAction = DeckActionType.OpenWebsite;
        canvas.Knobs[0].PressActionParameter = "https://tap.test";

        canvas.OnKnobPressed(0, true);

        Assert.Equal(new[] { "OpenWebsite:https://tap.test" }, system.Opened);          // at once, as before T-05
        canvas.OnKnobPressed(0, false);
        Assert.Single(system.Opened);
    }

    [AvaloniaFact]
    public void WithAHoldBinding_TheTapWaitsForTheRelease_AndAHoldRunsTheHoldBinding()
    {
        var (canvas, system, _) = Create();
        GiveThreeBindings(canvas.Knobs[2]);

        canvas.OnKnobPressed(2, true);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(system.Opened);                                                    // down: nothing yet, it may become a hold
        canvas.OnKnobPressed(2, false);
        WaitUntil(() => system.Opened.Count >= 1);
        Assert.DoesNotContain(system.Opened, o => o.Contains("hold.exe"));

        // a long press: the hold fires by itself and the release adds no tap
        system.Opened.Clear();
        canvas.OnKnobPressed(2, true);
        WaitUntil(() => system.Opened.Any(o => o == "OpenApplication:hold.exe"));
        canvas.OnKnobPressed(2, false);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "OpenApplication:hold.exe" }, system.Opened);
    }

    [AvaloniaFact]
    public void TwoQuickClicksOfTheDial_RunTheDoubleBinding_AndNotTheTap()
    {
        var (canvas, system, _) = Create();
        var dial = canvas.Dial!;
        dial.PressAction = DeckActionType.OpenWebsite;
        dial.PressActionParameter = "https://dial-tap.test";
        dial.Gestures.DoubleAction = DeckActionType.OpenWebsite;
        dial.Gestures.DoubleParameter = "https://dial-double.test";

        canvas.OnDialPressed(true);
        canvas.OnDialPressed(false);
        canvas.OnDialPressed(true);
        canvas.OnDialPressed(false);
        WaitUntil(() => system.Opened.Count >= 1);
        Thread.Sleep(450);                                                              // a late tap would show up now
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "OpenWebsite:https://dial-double.test" }, system.Opened);
    }

    // ── saving ──────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void TheBindings_AreSavedWithTheProfile_AndComeBack()
    {
        var (canvas, _, profiles) = Create();
        GiveThreeBindings(canvas.Knobs[1]);
        canvas.Dial!.Gestures.HoldAction = DeckActionType.MediaPlayPause;

        canvas.SaveCurrentStateToActiveProfile();
        var saved = profiles.GetActiveProfile();

        Assert.Null(saved.Knobs[0].Gestures);                                           // a control with only a tap stays old-style
        Assert.Equal(DeckActionType.OpenApplication, saved.Knobs[1].Gestures!.Hold!.Action);
        Assert.Equal("hold.exe", saved.Knobs[1].Gestures!.Hold!.ActionParameter);
        Assert.Equal("https://double.test", saved.Knobs[1].Gestures!.Double!.ActionParameter);
        Assert.Equal(DeckActionType.MediaPlayPause, saved.Dial!.Gestures!.Hold!.Action);
        Assert.Null(saved.Dial.Gestures.Double);

        var (other, _, _) = Create();
        other.ApplyProfile(saved);
        Assert.Equal(DeckActionType.OpenApplication, other.Knobs[1].Gestures.HoldAction);
        Assert.Equal("https://double.test", other.Knobs[1].Gestures.DoubleParameter);
        Assert.False(other.Knobs[0].Gestures.HasAny);
        Assert.Equal(DeckActionType.MediaPlayPause, other.Dial!.Gestures.HoldAction);
    }

    [AvaloniaFact]
    public void AProfileFromBeforeT05_LoadsWithoutGestures()
    {
        const string oldKnob = """{"Index":1,"RotateAction":0,"PressAction":0,"PressActionParameter":"","LedMode":0,"ColorHex":"#00E5A3","Brightness":100,"Speed":50}""";
        var model = JsonSerializer.Deserialize<KnobAssignmentModel>(oldKnob)!;
        Assert.Null(model.Gestures);

        var gestures = new ControlGestures();
        gestures.Load(model.Gestures);
        Assert.False(gestures.HasAny);
        Assert.Null(gestures.ToModel());
    }

    [AvaloniaFact]
    public void ADestructiveHold_IsHeldAsLongAsAPowerKey()
    {
        var gestures = new ControlGestures { HoldAction = DeckActionType.SystemShutdown };

        Assert.Equal(PowerActionGuard.HoldToConfirmMs, gestures.Bindings.HoldMs);
        Assert.Null(new ControlGestures { HoldAction = DeckActionType.MediaPlayPause }.Bindings.HoldMs);
    }

    [AvaloniaFact]
    public void TheEditor_NotifiesTheStudio_AndRenders()
    {
        var knob = new KnobItemViewModel { Index = 0 };
        int saves = 0;
        knob.ActionChangedCallback = _ => saves++;

        knob.Gestures.SelectedHoldOption = ControlGestures.Options.First(o => o.Action == DeckActionType.MasterMute);
        knob.Gestures.DoubleAction = DeckActionType.MediaNext;
        knob.Gestures.DoubleParameter = "x";

        Assert.Equal(DeckActionType.MasterMute, knob.Gestures.HoldAction);
        Assert.True(saves >= 3);
        Assert.True(File.Exists(Shot.Render(new ControlGesturesView { DataContext = knob.Gestures }, "inspector_control_gestures", 340, 420)));
    }
}
