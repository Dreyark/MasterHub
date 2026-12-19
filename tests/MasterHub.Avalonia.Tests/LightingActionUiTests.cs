using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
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
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>T-18: the "Lighting effect" key puts the base, the faders or the knobs in an effect, and gives them back to the profile.</summary>
public sealed class LightingActionUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_lighting_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private (CanvasViewModel Canvas, BlankDeckStartupTests.RecordingDevice Device, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var proxy = DispatchProxy.Create<IMasterHubDeviceService, BlankDeckStartupTests.RecordingDevice>();
        var canvas = new CanvasViewModel(proxy, F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        canvas.ApplyProfile(profiles.GetActiveProfile());
        var device = (BlankDeckStartupTests.RecordingDevice)(object)proxy;
        device.Calls.Clear();
        return (canvas, device, profiles);
    }

    private static void Press(CanvasViewModel canvas, string parameter, int keyIndex = 0)
    {
        var key = canvas.Keys[keyIndex];
        key.AssignedAction = DeckActionType.LightingEffect;
        key.ActionParameter = parameter;
        canvas.ExecuteKeyAction(key);
    }

    private static IEnumerable<(string Name, object?[] Args)> Of(BlankDeckStartupTests.RecordingDevice d, params string[] names) =>
        d.Calls.Where(c => names.Contains(c.Name));

    [AvaloniaFact]
    public void ABaseEffect_SendsTheColourFirst_ThenTheEffect_ThenTheSpeed()
    {
        var (canvas, device, _) = Create();

        Press(canvas, "base:breathing:#ff0000:60");

        var calls = Of(device, "SetBaseLedColor", "SetBaseLedMode", "SetLedSpeed").ToList();
        Assert.Equal(new[] { "SetBaseLedColor", "SetBaseLedMode", "SetLedSpeed" }, calls.Select(c => c.Name));   // a colour puts the module in static mode: the effect has to come after it
        Assert.True((byte)calls[0].Args[0]! > 200 && (byte)calls[0].Args[1]! < 30 && (byte)calls[0].Args[2]! < 30, "red");
        Assert.Equal(LedEffect.Breathing, calls[1].Args[0]);
        Assert.Equal((byte)60, calls[2].Args[0]);
        Assert.Contains(LightingTarget.Base, canvas.LightingTargetsInEffect);
        Assert.DoesNotContain(device.Calls, c => c.Name.Contains("Knob") || c.Name.Contains("Slider"));   // only what the key names
    }

    [AvaloniaFact]
    public void OnTheDarkDefault_AnEffectIsStillVisible_BecauseItAsksForLight()
    {
        var (canvas, device, _) = Create();
        Assert.All(canvas.Knobs, k => Assert.Equal(0, k.Brightness));              // the deck starts dark

        Press(canvas, "knobs:rainbow");

        Assert.Equal(new[] { 0, 1, 2 }, Of(device, "SetKnobLedMode").Select(c => Convert.ToInt32(c.Args[0])).Order());
        Assert.All(Of(device, "SetKnobLedMode"), c => Assert.Equal(KnobLedMode.Rainbow, c.Args[1]));
        Assert.All(Of(device, "SetKnobLedBrightness"), c => Assert.Equal((byte)100, c.Args[1]));   // brightness 0 would hide it
        Assert.DoesNotContain(device.Calls, c => c.Name == "SetKnobLedColor");                      // rainbow needs no colour
    }

    [AvaloniaFact]
    public void AnEffectThatNeedsAColour_GetsWhiteWhenTheKeyNamesNone_NeverBlack()
    {
        var (canvas, device, _) = Create();

        Press(canvas, "faders:breathing");

        var colours = Of(device, "SetSliderLedColor").ToList();
        Assert.Equal(5, colours.Select(c => Convert.ToInt32(c.Args[0])).Distinct().Count());
        Assert.All(colours, c => Assert.True((byte)c.Args[1]! > 200 && (byte)c.Args[2]! > 200 && (byte)c.Args[3]! > 200, "white"));
        Assert.All(Of(device, "SetSliderLedMode"), c => Assert.Equal(LedEffect.Breathing, c.Args[1]));
    }

    [AvaloniaFact]
    public void All_ReachesTheBase_TheFadersAndTheKnobs_AndProfileGivesThemBackDark()
    {
        var (canvas, device, _) = Create();

        Press(canvas, "all:strobe:#ffffff");
        Assert.Equal(new[] { LightingTarget.Base, LightingTarget.Faders, LightingTarget.Knobs }.Order(), canvas.LightingTargetsInEffect.Order());
        Assert.NotEmpty(Of(device, "SetBaseLedMode"));
        Assert.NotEmpty(Of(device, "SetSliderLedMode"));
        Assert.NotEmpty(Of(device, "SetKnobLedMode"));

        device.Calls.Clear();
        Press(canvas, "all:profile");

        Assert.Empty(canvas.LightingTargetsInEffect);
        // the blank profile is dark: everything goes back to black and off
        Assert.All(Of(device, "SetBaseLedColor"), c => Assert.True(c.Args.Cast<byte>().All(v => v == 0)));
        Assert.All(Of(device, "SetSliderLedColor"), c => Assert.True(c.Args.Skip(1).Cast<byte>().All(v => v == 0)));
        Assert.All(Of(device, "SetKnobLedColor"), c => Assert.True(c.Args.Skip(1).Cast<byte>().All(v => v == 0)));
        Assert.All(Of(device, "SetKnobLedBrightness"), c => Assert.Equal((byte)0, c.Args[1]));
        Assert.All(Of(device, "SetKnobLedMode"), c => Assert.Equal(KnobLedMode.Static, c.Args[1]));
    }

    [AvaloniaFact]
    public void GivingBackOneTarget_LeavesTheOthersAlone()
    {
        var (canvas, device, _) = Create();
        Press(canvas, "all:rainbow");
        device.Calls.Clear();

        Press(canvas, "faders:profile");

        Assert.Equal(new[] { LightingTarget.Base, LightingTarget.Knobs }.Order(), canvas.LightingTargetsInEffect.Order());
        Assert.NotEmpty(Of(device, "SetSliderLedColor"));
        Assert.DoesNotContain(device.Calls, c => c.Name.Contains("Knob") || c.Name.StartsWith("SetBase"));
    }

    [AvaloniaFact]
    public void TheEdgeLightOfTheProfile_DoesNotOverwriteAnEffectThatIsOn_UntilItIsGivenBack()
    {
        var (canvas, device, _) = Create();
        Press(canvas, "base:breathing:#ff0000");
        device.Calls.Clear();

        canvas.PushAllHardwareState();                                           // the deck woke up: it gets its profile's lights again…
        Assert.Empty(canvas.LightingTargetsInEffect);                            // …so the key's effects are over (they are "for now")
        Assert.NotEmpty(Of(device, "SetBaseLedColor"));

        Press(canvas, "base:rainbow");
        device.Calls.Clear();
        canvas.ApplyBaseEdge();
        Assert.Empty(Of(device, "SetBaseLedColor"));                             // while an effect is on, the profile's edge colour is not pushed over it
    }

    [AvaloniaFact]
    public void ADifferentProfile_EndsTheEffects()
    {
        var (canvas, _, profiles) = Create();
        Press(canvas, "all:rainbow");

        canvas.ApplyProfile(profiles.CreateProfile("Other", setAsActive: false));

        Assert.Empty(canvas.LightingTargetsInEffect);
    }

    [AvaloniaFact]
    public void ABadParameter_DoesNothing_AndTheKeyKnowsItsOwnActionName()
    {
        var (canvas, device, _) = Create();

        Press(canvas, "base:disco");
        Press(canvas, "");

        Assert.DoesNotContain(device.Calls, c => c.Name.Contains("Led"));
        Assert.Empty(canvas.LightingTargetsInEffect);
        Assert.True(canvas.Keys[0].RequiresActionParameter);
        Assert.False(string.IsNullOrWhiteSpace(canvas.Keys[0].ActionDisplayName));
    }

    [AvaloniaFact]
    public void InAMultiAction_TheStepsRunInOrder()
    {
        var (canvas, device, _) = Create();
        var key = canvas.Keys[4];
        key.AssignedAction = DeckActionType.MultiAction;
        key.ActionParameter = "LightingEffect|base:breathing:#ff0000;LightingEffect|knobs:rainbow";

        canvas.ExecuteKeyAction(key);
        var until = DateTime.UtcNow.AddSeconds(5);
        while (canvas.LightingTargetsInEffect.Count < 2 && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }

        Assert.Contains(LightingTarget.Base, canvas.LightingTargetsInEffect);
        Assert.Contains(LightingTarget.Knobs, canvas.LightingTargetsInEffect);
        Assert.Equal(LedEffect.Breathing, Of(device, "SetBaseLedMode").Single().Args[0]);
    }
}
