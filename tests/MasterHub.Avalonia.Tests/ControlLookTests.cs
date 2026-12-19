using System.Reflection;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.Views.Inspector;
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
using MasterHub.Core.Looks;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>T-12 on the knobs' LED rings and the dial: "When" rules colour them while a condition holds, and nothing is lit without a rule.</summary>
public sealed class ControlLookTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_ctl_look_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private sealed class FixedSignals : ILookSignals
    {
        public double Cpu { get; set; }
        public double Ram { get; set; }
        public double Gpu { get; set; }
        public double CpuTemp { get; set; }
        public double GpuTemp { get; set; }
        public bool MusicPlaying { get; set; }
        public bool MicMuted { get; set; }
        public bool MasterMuted { get; set; }
        public string? ForegroundApp { get; set; }
        public string? Song { get; set; }
        public string? Artist { get; set; }
        public DateTime Now { get; set; } = new(2026, 11, 17, 12, 0, 0);
    }

    private (CanvasViewModel Canvas, BlankDeckStartupTests.RecordingDevice Device, FixedSignals Signals, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var device = DispatchProxy.Create<IMasterHubDeviceService, BlankDeckStartupTests.RecordingDevice>();
        var canvas = new CanvasViewModel(device, F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        var signals = new FixedSignals();
        canvas.LookSignalSource = signals;
        canvas.ApplyProfile(profiles.GetActiveProfile());
        var recorder = (BlankDeckStartupTests.RecordingDevice)(object)device;
        recorder.Calls.Clear();
        return (canvas, recorder, signals, profiles);
    }

    private static KeyLookRule CpuRule(string color = "#FF0000", double limit = 80) => new()
    {
        When = new KeyLookCondition { Kind = LookConditionKind.CpuAbove, Threshold = limit },
        BackgroundColorHex = color
    };

    private static List<(string Name, object?[] Args)> LedCalls(BlankDeckStartupTests.RecordingDevice d, int knob) =>
        d.Calls.Where(c => c.Name is "SetKnobLedColor" or "SetKnobLedMode" or "SetKnobLedBrightness" && Convert.ToInt32(c.Args[0]) == knob).ToList();

    // ── the ring ────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ARuleThatHolds_LightsTheRing_EvenOnTheDarkDefault_AndItGoesDarkAgain()
    {
        var (canvas, device, signals, _) = Create();
        canvas.Knobs[1].Looks.Load(new List<KeyLookRule> { CpuRule("#FF0000") });
        Assert.Equal(0, canvas.Knobs[1].Brightness);                       // the dark default: the ring is off

        signals.Cpu = 90;
        canvas.EvaluateControlLooks(signals);

        var lit = LedCalls(device, 1);
        var colour = lit.Last(c => c.Name == "SetKnobLedColor").Args;
        Assert.True((byte)colour[1]! > 200 && (byte)colour[2]! < 30 && (byte)colour[3]! < 30, "the ring is red");
        Assert.Equal((byte)100, lit.Last(c => c.Name == "SetKnobLedBrightness").Args[1]);   // brightness 0 would hide the rule's colour
        Assert.Equal(KnobLedMode.Static, lit.Last(c => c.Name == "SetKnobLedMode").Args[1]);

        device.Calls.Clear();
        signals.Cpu = 50;                                                  // well below the limit: the rule lets go
        canvas.EvaluateControlLooks(signals);

        Assert.Equal(new object[] { 1, (byte)0, (byte)0, (byte)0 }, LedCalls(device, 1).Last(c => c.Name == "SetKnobLedColor").Args);
        Assert.Equal((byte)0, LedCalls(device, 1).Last(c => c.Name == "SetKnobLedBrightness").Args[1]);
        Assert.Empty(LedCalls(device, 0));                                 // the other rings were never touched
    }

    [AvaloniaFact]
    public void WithoutRules_NothingIsSent_AndAValueHoveringAroundTheLimitDoesNotFlicker()
    {
        var (canvas, device, signals, _) = Create();
        signals.Cpu = 99;
        canvas.EvaluateControlLooks(signals);
        Assert.DoesNotContain(device.Calls, c => c.Name.Contains("Led") || c.Name == "SetDialColor");      // a deck with no rules stays dark and quiet

        canvas.Knobs[0].Looks.Load(new List<KeyLookRule> { CpuRule() });
        canvas.EvaluateControlLooks(signals);                              // 99 >= 80: on
        int sends = device.Calls.Count(c => c.Name == "SetKnobLedColor");
        canvas.EvaluateControlLooks(signals);                              // nothing changed: nothing sent
        Assert.Equal(sends, device.Calls.Count(c => c.Name == "SetKnobLedColor"));

        signals.Cpu = 78;                                                  // just under 80, but inside the 5-point margin: still on
        canvas.EvaluateControlLooks(signals);
        Assert.Equal(sends, device.Calls.Count(c => c.Name == "SetKnobLedColor"));
    }

    [AvaloniaFact]
    public void ALaterRuleWins_AndABrightnessTheUserSetIsKept()
    {
        var (canvas, device, signals, _) = Create();
        var knob = canvas.Knobs[2];
        knob.Brightness = 40;
        knob.Looks.Load(new List<KeyLookRule> { CpuRule("#FF0000"), CpuRule("#0000FF", limit: 50) });
        device.Calls.Clear();

        signals.Cpu = 90;
        canvas.EvaluateControlLooks(signals);

        var colour = LedCalls(device, 2).Last(c => c.Name == "SetKnobLedColor").Args;
        Assert.True((byte)colour[3]! > 30 && (byte)colour[1]! < 20, "the later rule (blue) wins");
        Assert.Equal((byte)40, LedCalls(device, 2).Last(c => c.Name == "SetKnobLedBrightness").Args[1]);
    }

    [AvaloniaFact]
    public void WhenTheDeckConnects_ARuleThatHoldsIsShownAtOnce_NotJustTheOwnColour()
    {
        var (canvas, device, signals, _) = Create();
        canvas.Knobs[0].Looks.Load(new List<KeyLookRule> { CpuRule("#00FF00") });
        signals.Cpu = 95;
        canvas.EvaluateControlLooks(signals);

        device.Calls.Clear();
        canvas.PushAllHardwareState();                                     // the deck was plugged in or woke up

        var colour = device.Calls.Last(c => c.Name == "SetKnobLedColor" && Convert.ToInt32(c.Args[0]) == 0).Args;
        Assert.True((byte)colour[2]! > 150, "still green");
    }

    // ── the dial ────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void TheDial_ShowsTheRuleColour_WhileItHolds_AndItsOwnAgain()
    {
        var (canvas, device, signals, _) = Create();
        canvas.Dial!.Looks.Load(new List<KeyLookRule> { CpuRule("#FF8800") });

        signals.Cpu = 90;
        canvas.EvaluateControlLooks(signals);
        var on = device.Calls.Last(c => c.Name == "SetDialColor").Args;
        Assert.Equal(new object[] { (byte)0xFF, (byte)0x88, (byte)0 }, on);

        signals.Cpu = 10;
        canvas.EvaluateControlLooks(signals);
        Assert.Equal(new object[] { (byte)0, (byte)0, (byte)0 }, device.Calls.Last(c => c.Name == "SetDialColor").Args);   // the dark default
    }

    [AvaloniaFact]
    public void ADialThatShowsAPicture_KeepsIt()
    {
        var (canvas, device, signals, _) = Create();
        string picture = Path.Combine(_dir, "face.png");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(picture, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        canvas.Dial!.ImagePath = picture;
        canvas.Dial.Looks.Load(new List<KeyLookRule> { CpuRule("#FF8800") });
        device.Calls.Clear();

        signals.Cpu = 90;
        canvas.EvaluateControlLooks(signals);

        Assert.DoesNotContain(device.Calls, c => c.Name == "SetDialColor");
    }

    // ── editing and saving ──────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void AddingARule_StartsTheLookTimer_RemovingItStopsIt_AndItIsSaved()
    {
        var (canvas, _, _, profiles) = Create();
        Assert.False(canvas.IsLookTimerRunning);                           // no rule: no timer, no cost

        var knob = canvas.Knobs[0];
        knob.Looks.AddCommand.Execute(null);
        var item = knob.Looks.Items.Single();
        Assert.Equal(ControlLooks.DefaultRuleColor, item.Rule.BackgroundColorHex);   // a new rule visibly does something
        Assert.False(canvas.IsLookTimerRunning);                           // "choose a condition" needs nothing yet

        item.SelectedCondition = item.Conditions.First(c => c.Kind == LookConditionKind.CpuAbove);
        Assert.True(canvas.IsLookTimerRunning);

        canvas.SaveCurrentStateToActiveProfile();
        Assert.Equal(LookConditionKind.CpuAbove, profiles.GetActiveProfile().Knobs[0].LookRules!.Single().When.Kind);
        Assert.Null(profiles.GetActiveProfile().Knobs[1].LookRules);       // a ring with no rules stays old-style

        knob.Looks.RemoveCommand.Execute(item);
        Assert.False(canvas.IsLookTimerRunning);
    }

    [AvaloniaFact]
    public void TheRules_AreSavedWithTheProfile_AndComeBack_AndAnOldProfileHasNone()
    {
        var (canvas, _, _, profiles) = Create();
        canvas.Knobs[2].Looks.Load(new List<KeyLookRule> { CpuRule("#112233", 70) });
        canvas.Dial!.Looks.Load(new List<KeyLookRule> { new() { When = new KeyLookCondition { Kind = LookConditionKind.MicMuted }, BackgroundColorHex = "#B3261E" } });

        canvas.SaveCurrentStateToActiveProfile();
        var saved = profiles.GetActiveProfile();
        var (other, _, _, _) = Create();
        other.ApplyProfile(saved);

        Assert.Equal("#112233", other.Knobs[2].Looks.Rules.Single().BackgroundColorHex);
        Assert.Equal(70, other.Knobs[2].Looks.Rules.Single().When.Threshold);
        Assert.Equal(LookConditionKind.MicMuted, other.Dial!.Looks.Rules.Single().When.Kind);
        Assert.False(other.Knobs[0].Looks.HasRules);

        const string old = """{"Index":1,"RotateAction":0,"PressAction":0,"PressActionParameter":"","LedMode":0,"ColorHex":"#00E5A3","Brightness":100,"Speed":50}""";
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<KnobAssignmentModel>(old)!.LookRules);
    }

    [AvaloniaFact]
    public void TheEditorRenders_ForAKnobAndForTheDial()
    {
        var knob = new KnobItemViewModel { Index = 0 };
        knob.Looks.AddCommand.Execute(null);
        var dial = new DialItemViewModel();

        Assert.False(string.IsNullOrWhiteSpace(knob.Looks.Hint));
        Assert.NotEqual(knob.Looks.Hint, dial.Looks.Hint);                 // the ring and the dial explain themselves differently
        Assert.True(File.Exists(Shot.Render(new ControlLooksView { DataContext = knob.Looks }, "inspector_control_looks", 340, 380)));
    }
}
