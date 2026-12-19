using System.Reflection;
using Avalonia.Headless.XUnit;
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
using MasterHub.Core.LiveValues;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using MasterHub.Avalonia.Services;

namespace MasterHub.UiTests;

/// <summary>T-11 on the deck: a calendar key blinks orange in the last minutes before the event, and "Press opens" opens its target.</summary>
public sealed class LiveValueBlinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_live_blink_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    /// <summary>Remembers what was opened; everything else does nothing.</summary>
    public class RecordingSystem : DispatchProxy
    {
        public List<string> Opened { get; } = new();

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m?.Name is "OpenWebsite" or "OpenApplication") Opened.Add($"{m.Name}:{args![0]}");
            return m?.ReturnType.IsValueType == true && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
        }
    }

    private sealed class FakeLive : ILiveValueService
    {
        public LiveReading Reading { get; set; } = LiveReading.Loading;
        public int Refreshes { get; private set; }
        public bool Paused { get; set; }
        public event Action<string>? ReadingChanged { add { } remove { } }
        public void SetDemand(IReadOnlyCollection<LiveValueSettings> visible) { }
        public LiveReading GetReading(LiveValueSettings settings) => Reading;
        public Task RefreshNowAsync(LiveValueSettings settings, CancellationToken cancellationToken = default) { Refreshes++; return Task.CompletedTask; }
        public bool IsCommandApproved(string commandLine) => true;
        public void ApproveCommand(string commandLine) { }
        public void Dispose() { }
    }

    private (CanvasViewModel Canvas, FakeLive Live, RecordingSystem System) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var live = new FakeLive();
        var system = DispatchProxy.Create<ISystemControlService, RecordingSystem>();
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), system,
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles,
            liveValues: live);
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return (canvas, live, (RecordingSystem)(object)system);
    }

    private static KeyItemViewModel CalendarKey(CanvasViewModel canvas)
    {
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.LiveValue;
        key.LoadLiveValue(new LiveValueSettings { Kind = LiveValueSourceKind.CalendarNext, Url = "https://cal.test/me.ics" });
        key.BackgroundColorHex = "#112233";
        return key;
    }

    [AvaloniaFact]
    public void ACalendarKey_BlinksOrange_AndTheTickAlternatesItWithTheNormalColour()
    {
        var (canvas, live, _) = Create();
        var key = CalendarKey(canvas);
        live.Reading = new LiveReading(LiveReadingState.Ok, "4 min", 4, "Review", Imminent: true);

        canvas.ApplyLiveReading(key);
        Assert.True(key.LiveBlink);
        Assert.True(canvas.IsLiveBlinkRunning);

        canvas.OnLiveBlinkTick();
        string first = key.RenderBackgroundHex;
        canvas.OnLiveBlinkTick();
        string second = key.RenderBackgroundHex;

        Assert.NotEqual(first, second);
        Assert.Contains("#112233", new[] { first, second });                // one half is the chosen colour…
        Assert.Contains("#B45309", new[] { first, second });                // …the other one is orange
    }

    [AvaloniaFact]
    public void TheBlink_StopsWhenTheEventIsNotImminentAnyMore_AndNeverTouchesOtherKeys()
    {
        var (canvas, live, _) = Create();
        var key = CalendarKey(canvas);
        var plain = canvas.Keys[1];
        plain.BackgroundColorHex = "#445566";

        live.Reading = new LiveReading(LiveReadingState.Ok, "3 min", 3, "Review", Imminent: true);
        canvas.ApplyLiveReading(key);
        Assert.True(canvas.IsLiveBlinkRunning);

        live.Reading = new LiveReading(LiveReadingState.Ok, "Now", 0, "Review");
        canvas.ApplyLiveReading(key);
        Assert.False(key.LiveBlink);
        Assert.Equal("#112233", key.RenderBackgroundHex);

        canvas.OnLiveBlinkTick();                                           // nothing blinks: the tick stops itself
        Assert.False(canvas.IsLiveBlinkRunning);
        Assert.Equal("#445566", plain.RenderBackgroundHex);
    }

    [AvaloniaFact]
    public void AnAlert_BeatsTheBlink()
    {
        var key = new KeyItemViewModel { Index = 0, AssignedAction = DeckActionType.LiveValue, BackgroundColorHex = "#112233" };
        key.LiveBlink = true;
        key.LiveBlinkOn = false;
        key.LiveSeverity = LiveSeverity.Alert;

        Assert.Equal("#B3261E", key.RenderBackgroundHex);
    }

    [AvaloniaFact]
    public void PressOpens_OpensTheAddressOrTheProgram_AndStillRefreshesTheValue()
    {
        var (canvas, live, system) = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.LiveValue;
        key.LoadLiveValue(new LiveValueSettings { Kind = LiveValueSourceKind.WebAddress, Url = "https://api.test/x", PressOpens = "https://dash.test/board" });

        Assert.True(canvas.TryExecuteLiveValueAction(key));
        Assert.Equal(new[] { "OpenWebsite:https://dash.test/board" }, system.Opened);
        Assert.Equal(1, live.Refreshes);

        key.LiveSettings.PressOpens = @"C:\Tools\grafana.exe";
        canvas.TryExecuteLiveValueAction(key);
        Assert.Equal(@"OpenApplication:C:\Tools\grafana.exe", system.Opened[^1]);
    }

    [AvaloniaFact]
    public void PressOpens_Empty_OpensNothing_AndTheEditorSavesTheTarget()
    {
        var (canvas, _, system) = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.LiveValue;
        key.LoadLiveValue(new LiveValueSettings { Kind = LiveValueSourceKind.WebAddress, Url = "https://api.test/x" });

        canvas.TryExecuteLiveValueAction(key);
        Assert.Empty(system.Opened);

        key.LiveEditor.PressOpens = "  https://dash.test/  ";
        Assert.Equal("https://dash.test/", key.LiveSettings.PressOpens);
        Assert.Equal("https://dash.test/", key.ToLiveModel()!.PressOpens);
    }
}
